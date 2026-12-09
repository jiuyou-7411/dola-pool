"""dola-pool 桌面便携版启动器。

双击 dola-pool.exe 后：
  1. 把工作目录切到程序所在目录（server.py 的 web/ 静态目录是相对 CWD 的）；
  2. 把所有数据（数据库、下载、账号、浏览器、配置）指向程序目录内，不写系统盘；
  3. 后台线程跑 uvicorn，轮询 /health 等它真的起来；
  4. 用 pywebview 开一个原生窗口；WebView2 不可用时退回默认浏览器；
  5. 关窗即停服务。

也可以直接 `py -3 desktop_launcher.py` 从源码跑（不打包时用）。
"""
from __future__ import annotations

import asyncio
import ctypes
import json
import os
import shutil
import socket
import sys
import threading
import time
import traceback
import urllib.error
import urllib.request
import webbrowser
from pathlib import Path

APP_NAME = "dola-pool"
DEFAULT_PORT = 8002
HEALTH_TIMEOUT = 180
CLOAK_VERSION = "146.0.7680.177.5"


# ---------------------------------------------------------------- 路径与环境

def app_dir() -> Path:
    """程序目录：打包后是 exe 所在目录，源码运行时是脚本所在目录。"""
    if getattr(sys, "frozen", False):
        return Path(sys.executable).resolve().parent
    return Path(__file__).resolve().parent


def read_env_file(path: Path) -> dict[str, str]:
    """按 config.py 同样的规则读 KEY=VALUE，只为拿到端口等少量值。"""
    values: dict[str, str] = {}
    try:
        text = path.read_text(encoding="utf-8-sig")
    except OSError:
        return values
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        values[key.strip()] = value.strip().strip('"').strip("'")
    return values


def port_is_free(port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            sock.bind(("127.0.0.1", port))
        except OSError:
            return False
    return True


def pick_port(preferred: int) -> int:
    for port in range(preferred, preferred + 30):
        if port_is_free(port):
            return port
    raise RuntimeError(f"{preferred}~{preferred + 29} 端口都被占用，请关掉占用程序后重试")


def redirect_std_streams(log_path: Path) -> None:
    """--windowed 打包后 sys.stdout/stderr 是 None，print 会直接崩。"""
    if sys.stdout is not None and sys.stderr is not None:
        return
    log_path.parent.mkdir(parents=True, exist_ok=True)
    stream = open(log_path, "a", encoding="utf-8", buffering=1)
    if sys.stdout is None:
        sys.stdout = stream
    if sys.stderr is None:
        sys.stderr = stream


def prepare_environment(root: Path) -> dict[str, str]:
    """设置便携模式的环境变量，必须在 import config / patchright 之前调用。"""
    env_file = root / "dola.env"
    file_values = read_env_file(env_file)

    browsers = root / "browsers"
    node = root / "node" / "node.exe"
    if not node.is_file():
        # PyInstaller 会把 patchright 自带的 node.exe 收进 _internal，
        # 便携版不额外放 node/，直接复用这份，避免依赖系统 Node。
        alt = root / "_internal" / "patchright" / "driver" / "node.exe"
        if alt.is_file():
            node = alt
    bin_dir = root / "bin"
    data = root / "data"
    data.mkdir(parents=True, exist_ok=True)

    # 这些路径由启动器独占，写死到程序目录，避免跟着系统走
    os.environ["PLAYWRIGHT_BROWSERS_PATH"] = str(browsers)
    if node.is_file():
        os.environ["DOLA_NODE"] = str(node)
    if (root / "extensions" / "dola30").is_dir():
        os.environ["DOLA_EXTENSION_DIR"] = str(root / "extensions" / "dola30")
    os.environ["DOLA_ENV_FILE"] = str(env_file)
    # 便携版没有 systemd / docker 更新程序，固定成 source 免得自动探测
    os.environ.setdefault("DOLA_DEPLOY_MODE", "source")
    os.environ.setdefault("DOLA_PORTABLE", "1")
    # 免费版 CloakBrowser 按并发会话计数，默认只给 1 个名额；
    # 面板里保存过就以面板为准（见 work_reply.apply_saved）。
    os.environ.setdefault("DOLA_WORK_15S_CONCURRENCY", "1")

    # CloakBrowser 内核随包放在 cloak\，指死路径就不会去联网下载
    cloak_exe = root / "cloak" / "chrome.exe"
    if cloak_exe.is_file():
        os.environ.setdefault("CLOAKBROWSER_BINARY_PATH", str(cloak_exe))
        os.environ.setdefault("CLOAKBROWSER_CACHE_DIR", str(root / "cloak-cache"))
        os.environ.setdefault("CLOAKBROWSER_VERSION", CLOAK_VERSION)
        os.environ.setdefault("CLOAKBROWSER_AUTO_UPDATE", "false")

    # 数据库 / 出片 / 参考图 / 缩略图全部落到 data/，删程序目录即彻底清理
    portable_paths = {
        "DOLA_DB_PATH": data / "tasks.db",
        "DOLA_POOL_DB_PATH": data / "pool_usage.db",
        "DOLA_DOWNLOAD_DIR": data / "downloads",
        "DOLA_REFERENCE_FILE_DIR": data / "refs",
        "DOLA_THUMB_DIR": data / "thumbs",
        "DOLA_UPDATE_DIR": data / "update",
    }
    for key, value in portable_paths.items():
        os.environ.setdefault(key, str(value))
    for key, value in portable_paths.items():
        if key.endswith("_DIR"):
            Path(value).mkdir(parents=True, exist_ok=True)
        else:
            Path(value).parent.mkdir(parents=True, exist_ok=True)
    for name in ("accounts", "logs"):
        (root / name).mkdir(parents=True, exist_ok=True)

    # 让内置的 ffmpeg/ffprobe 优先于系统版本
    if bin_dir.is_dir():
        os.environ["PATH"] = str(bin_dir) + os.pathsep + os.environ.get("PATH", "")

    preferred = DEFAULT_PORT
    try:
        preferred = int(file_values.get("DOLA_PORT") or DEFAULT_PORT)
    except ValueError:
        preferred = DEFAULT_PORT
    port = pick_port(preferred)
    os.environ["DOLA_PORT"] = str(port)
    public_base = (file_values.get("DOLA_PUBLIC_BASE") or "").strip()
    local_base = not public_base or "127.0.0.1" in public_base or "localhost" in public_base
    if local_base:
        os.environ["DOLA_PUBLIC_BASE"] = f"http://127.0.0.1:{port}"

    # 凭据加密密钥固定放 data/，不依赖 _internal 里的文件
    if not os.environ.get("DOLA_CRED_KEY"):
        key_file = data / "cred.key"
        if key_file.is_file():
            os.environ["DOLA_CRED_KEY"] = key_file.read_text(encoding="utf-8").strip()
        else:
            from cryptography.fernet import Fernet

            key = Fernet.generate_key().decode()
            key_file.write_text(key, encoding="utf-8")
            os.environ["DOLA_CRED_KEY"] = key

    return {"port": port, "env_file": str(env_file)}


def ensure_env_file(root: Path) -> None:
    """首次运行生成 dola.env：随机 API Key + 稳定的凭据加密密钥。"""
    env_file = root / "dola.env"
    if env_file.exists():
        return
    template = root / "dola.env.example"
    api_key = "sk-dola-" + os.urandom(16).hex()
    lines: list[str] = []
    if template.is_file():
        for raw in template.read_text(encoding="utf-8-sig").splitlines():
            if raw.startswith("DOLA_API_KEYS="):
                lines.append(f"DOLA_API_KEYS={api_key}")
            elif raw.startswith("PLAYWRIGHT_BROWSERS_PATH="):
                lines.append(f"PLAYWRIGHT_BROWSERS_PATH={root / 'browsers'}")
            elif raw.startswith("DOLA_NODE="):
                node = root / "node" / "node.exe"
                if not node.is_file():
                    alt = root / "_internal" / "patchright" / "driver" / "node.exe"
                    if alt.is_file():
                        node = alt
                if node.is_file():
                    lines.append(f"DOLA_NODE={node}")
            elif raw.startswith("DOLA_PROXY="):
                lines.append("DOLA_PROXY=")
            else:
                lines.append(raw)
    else:
        lines = [
            "DOLA_HOST=127.0.0.1",
            f"DOLA_PORT={DEFAULT_PORT}",
            f"DOLA_API_KEYS={api_key}",
            "DOLA_PROXY=",
        ]
    lines.append("")
    env_file.write_text("\n".join(lines) + "\n", encoding="utf-8")


# ---------------------------------------------------------------- 服务线程

class ServerThread(threading.Thread):
    def __init__(self, app, port: int):
        super().__init__(daemon=True, name="uvicorn")
        import uvicorn

        self.port = port
        self.config = uvicorn.Config(
            app,
            host="127.0.0.1",
            port=port,
            log_level="info",
            access_log=False,
            log_config=None,
        )
        self.server = uvicorn.Server(self.config)

    def run(self) -> None:
        try:
            self.server.run()
        except Exception:
            traceback.print_exc()

    def stop(self) -> None:
        self.server.should_exit = True

    def shutdown(self, grace: float = 20.0) -> None:
        self.stop()
        self.join(timeout=grace)
        if self.is_alive():
            self.server.force_exit = True
            self.join(timeout=8)


def wait_healthy(port: int, timeout: float = HEALTH_TIMEOUT) -> bool:
    url = f"http://127.0.0.1:{port}/health"
    deadline = time.time() + timeout
    while time.time() < deadline:
        try:
            with urllib.request.urlopen(url, timeout=2) as resp:
                if resp.status == 200:
                    return True
        except (urllib.error.URLError, OSError, ValueError):
            pass
        time.sleep(0.4)
    return False


# ---------------------------------------------------------------- CloakBrowser 自检

def cloak_selftest(root: Path) -> bool:
    """真启动一次内置内核，确认 15 秒工作模式可用；结果写 logs/cloak-selftest.log。"""
    log_path = root / "logs" / "cloak-selftest.log"
    log_path.parent.mkdir(parents=True, exist_ok=True)
    lines: list[str] = []
    profile = root / "data" / "cloak-selftest-profile"
    ok = False

    def log(text: str) -> None:
        print(f"[cloak-selftest] {text}")
        lines.append(text)

    try:
        from cloakbrowser.config import CHROMIUM_VERSION, get_binary_path

        log(f"version={CHROMIUM_VERSION}")
        override = os.environ.get("CLOAKBROWSER_BINARY_PATH")
        binary = Path(override) if override else get_binary_path()
        log(f"binary={binary}")
        log(f"exists={binary.is_file()}")
        if not binary.is_file():
            raise FileNotFoundError(f"内核不存在：{binary}")

        from cloakbrowser import launch_persistent_context_async

        async def _run() -> str:
            ctx = await launch_persistent_context_async(
                str(profile),
                headless=True,
            )
            try:
                page = ctx.pages[0] if getattr(ctx, "pages", None) else await ctx.new_page()
                await page.goto("data:text/html,<title>cloak-ok</title>")
                return await page.title()
            finally:
                await ctx.close()

        title = asyncio.run(asyncio.wait_for(_run(), 120))
        log(f"title={title}")
        ok = title == "cloak-ok"
        log("OK" if ok else "FAIL title mismatch")
    except Exception:
        log("FAIL")
        log(traceback.format_exc())
    finally:
        for _ in range(5):
            try:
                shutil.rmtree(profile, ignore_errors=False)
                break
            except OSError:
                time.sleep(0.6)
        log_path.write_text("\n".join(lines) + "\n", encoding="utf-8")

    return ok


# ---------------------------------------------------------------- 单实例

def single_instance_lock() -> bool:
    """返回 True 表示本进程是第一个实例。"""
    try:
        kernel32 = ctypes.windll.kernel32
        handle = kernel32.CreateMutexW(None, False, "Global\\dola-pool-portable")
        if not handle:
            return True
        if kernel32.GetLastError() == 183:  # ERROR_ALREADY_EXISTS
            return False
        globals()["_MUTEX"] = handle
        return True
    except Exception:
        return True


def show_message(title: str, text: str) -> None:
    try:
        ctypes.windll.user32.MessageBoxW(None, text, title, 0x10)
    except Exception:
        print(f"{title}: {text}")


# ---------------------------------------------------------------- 主流程

def main() -> int:
    root = app_dir()
    os.chdir(root)
    if str(root) not in sys.path:
        sys.path.insert(0, str(root))

    redirect_std_streams(root / "logs" / "console.log")

    # 打包脚本用这个模式验证内置内核；不参与单实例判断，避免被正在运行的实例挡住
    selftest_only = os.getenv("DOLA_CLOAK_SELFTEST") == "1" and os.getenv("DOLA_CLOAK_SELFTEST_ONLY") == "1"
    if selftest_only:
        ensure_env_file(root)
        prepare_environment(root)
        return 0 if cloak_selftest(root) else 1

    if not single_instance_lock():
        runtime = root / "runtime.json"
        try:
            port = json.loads(runtime.read_text(encoding="utf-8"))["port"]
            webbrowser.open(f"http://127.0.0.1:{port}/")
        except Exception:
            show_message(APP_NAME, "dola-pool 已经在运行了。\n\n请查看任务栏，或稍后重试。")
        return 0

    ensure_env_file(root)
    info = prepare_environment(root)
    port = info["port"]

    print(f"[launcher] 程序目录 {root}")
    print(f"[launcher] 端口 {port}")

    if os.getenv("DOLA_CLOAK_SELFTEST") == "1":
        ok = cloak_selftest(root)
        if os.getenv("DOLA_CLOAK_SELFTEST_ONLY") == "1":
            return 0 if ok else 1

    try:
        from server import app
    except Exception:
        traceback.print_exc()
        show_message(APP_NAME, "启动失败：服务模块加载出错。\n\n详情见 logs\\console.log")
        return 1

    server = ServerThread(app, port)
    server.start()

    if not wait_healthy(port):
        server.stop()
        show_message(APP_NAME, "启动超时：服务没有在 3 分钟内就绪。\n\n详情见 logs\\console.log")
        return 1

    url = f"http://127.0.0.1:{port}/"
    (root / "runtime.json").write_text(json.dumps({"port": port, "url": url}), encoding="utf-8")
    print(f"[launcher] 已就绪 {url}")

    try:
        import webview
    except Exception:
        webview = None

    if os.getenv("DOLA_LAUNCHER_NO_WINDOW") == "1":
        print("[launcher] DOLA_LAUNCHER_NO_WINDOW=1，只跑服务不开窗口")
        try:
            while True:
                time.sleep(1)
        except KeyboardInterrupt:
            pass
        finally:
            server.shutdown()
        return 0

    try:
        if webview is not None:
            window = webview.create_window(
                f"dola-pool  {url}", url, width=1440, height=920, min_size=(1024, 700)
            )
            icon = root / "assets" / "dola-pool.ico"
            webview.start(icon=str(icon) if icon.is_file() else None)
            del window
        else:
            webbrowser.open(url)
            print("[launcher] 没有可用的内嵌浏览器，已用系统浏览器打开。按 Ctrl+C 退出。")
            while True:
                time.sleep(1)
    except KeyboardInterrupt:
        pass
    except Exception:
        traceback.print_exc()
        webbrowser.open(url)
        while True:
            time.sleep(1)
    finally:
        print("[launcher] 正在停止服务...")
        server.shutdown()
        try:
            (root / "runtime.json").unlink()
        except OSError:
            pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
