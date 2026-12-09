# dola-pool Windows 桌面客户端

给不想装 Python、不想敲命令的人用的版本。下载一个文件，双击就能用。

提供两种安装方式，功能完全一样，任选一种：

| 文件 | 适合谁 | 说明 |
|---|---|---|
| `dola-pool.exe`（便携版） | 想放 U 盘 / 不想装东西 | 单文件，双击自动解压到 `%LOCALAPPDATA%\dola-pool\app`，之后秒开 |
| `dola-pool-setup.exe`（安装包） | 想出现在开始菜单 / 要卸载程序 | 可选安装路径、桌面快捷方式、开始菜单、控制面板卸载 |

两个文件都在 [Releases](https://github.com/Roins-hub/dola-pool/releases/latest) 里下载，不要下 `Source code` 那两个压缩包（那是源码）。

> 程序没有购买代码签名证书，第一次运行 Windows 会弹蓝色的 SmartScreen 提示。
> 点「更多信息」→「仍要运行」即可。这是正常的，不是病毒。

---

## 一、便携版怎么用

1. 下载 `dola-pool.exe`，放到任意文件夹（建议非系统盘，例如 `D:\dola-pool\`）。
2. 双击它。
3. 第一次启动会解压运行文件，**等 1～2 分钟**，会显示进度条，属于正常现象。
4. 解压完会自动打开面板窗口，标题栏里带 `http://127.0.0.1:8002/`。
5. 以后再双击就是秒开（2 秒左右）。

> 便携版的数据不在 exe 旁边，在 `%LOCALAPPDATA%\dola-pool\app\`。
> 想彻底删除：关掉程序，删掉 `%LOCALAPPDATA%\dola-pool` 整个文件夹。

## 二、安装包怎么用

1. 下载 `dola-pool-setup.exe`，双击。
2. 选择安装路径（默认 `%LOCALAPPDATA%\Programs\dola-pool`，不需要管理员权限）。
3. 勾选要不要桌面快捷方式，点「安装」。
4. 装完可以直接勾「立即运行」。
5. 卸载：开始菜单 → `dola-pool` → `卸载 dola-pool`，或控制面板 →「程序和功能」。

静默安装（给批量部署用）：

```bat
dola-pool-setup.exe /S /DIR="D:\dola-pool"
```

卸载时可以选择保留 `data\` 和 `accounts\`（换新版本不丢账号和任务记录）。

---

## 三、登录

首次启动会自动创建管理员账号：

| 项目 | 值 |
|---|---|
| 用户名 | `admin` |
| 初始密码 | `admin123` |

登录框里用户名已经预填 `admin`，只要输入密码即可。**登录后第一件事就是改密码。**

改密码：左侧「设置」→「登录密码」→ 输入新密码（至少 6 位）→ 保存。

> 密码用 PBKDF2 加盐存在 `data\pool_usage.db`，不是明文。
> 忘记密码只能删掉 `data\pool_usage.db` 重新初始化，账号和额度记录会一起丢失。

## 四、配代理

dola.com 只接受日本、韩国 IP，国内直连会一直失败。

桌面版**默认不写死任何代理**，所以本机没装 Clash 也不会启动报错。

**方法 A：面板里配（推荐，多账号可以分别走不同出口）**

1. 登录面板。
2. 左侧「代理管理」→ 新增代理，填日韩出口。
3. 在「账号管理」里把账号绑到这个代理上。

**方法 B：改配置文件做全局默认代理**

1. 打开程序目录里的 `dola.env`（便携版在 `%LOCALAPPDATA%\dola-pool\app\dola-pool-portable\`）。
2. 找到 `DOLA_PROXY=` 这一行，填上代理地址：

   ```
   DOLA_PROXY=http://用户名:密码@jp-proxy.example.com:3128
   ```

3. 保存，重启程序。

> 代理在本机（比如 Clash 的 `127.0.0.1:7890`）就填 `DOLA_PROXY=http://127.0.0.1:7890`。

## 五、15 秒工作模式

「设置 → 2.0 的 15 秒」用来出 2.0 的 15 秒视频，靠内置的 CloakBrowser 内核。

内核（约 540 MB）已经打进 exe 里了，**不需要联网下载，也不需要另装**：

1. 进「设置 → 2.0 的 15 秒」。
2. 勾选「开启」，同时运行几单建议填 `1`。
3. 保存。列表里 2.0 的时长会多出 `15` 和 `30`。

## 六、目录说明

便携版解压后（`%LOCALAPPDATA%\dola-pool\app\dola-pool-portable\`）：

| 路径 | 作用 |
|---|---|
| `dola-pool.exe` | 主程序 |
| `dola.env` | 配置（端口、代理、API Key） |
| `data\` | 数据库、成片、缩略图、参考图 |
| `data\pool_usage.db` | 管理员账号、号池额度 |
| `data\tasks.db` | 任务记录 |
| `accounts\` | 账号登录态 |
| `logs\console.log` | 运行日志，出问题先看这里 |
| `browsers\` `cloak\` `bin\` | 内置浏览器内核和 ffmpeg，别删 |
| `web\` `extensions\` | 面板和浏览器插件，别删 |

## 七、常见问题

**1. 双击没反应 / 卡在解压**

第一次解压 757 MB 需要 1～2 分钟，看进度条。超过 5 分钟还没动静，看 `%LOCALAPPDATA%\dola-pool\boot.log`。

**2. 杀毒软件报毒**

PyInstaller 打包的程序经常被误报。把整个目录加白名单，或换用安装包版本。

**3. 提示端口被占用**

程序会自动从 8002 往后找空端口，窗口标题里的地址就是实际端口。

**4. 白屏 / 打不开内嵌窗口**

系统缺 WebView2。程序会自动改用默认浏览器打开，功能一样。想用内嵌窗口就装一下微软的 WebView2 Runtime。

**5. 出片一直失败，日志里有 403 或访问频繁**

代理不通或出口 IP 被限流。换日韩节点，或把该账号停一会儿。

**6. 提示找不到 node**

内置 node 在 `_internal\patchright\driver\node.exe`。被删了就重新解压 / 重装。

**7. 想彻底重来**

关掉程序，删掉 `data\`、`accounts\`、`dola.env`，再启动，会当第一次运行处理。

## 八、注意

- 程序只监听 `127.0.0.1`，同局域网其他机器访问不到。
- 不要外传 `dola.env` 和 `accounts\`，里面有 API Key 和登录态。
- 不要把这个目录放进网盘同步目录，数据库运行中被同步容易损坏。

## 九、自己从源码打包

需要 Windows + Python 3.11 + .NET Framework 4.x（系统自带）。

```powershell
cd dola-pool
python -m venv .venv-build
.\.venv-build\Scripts\python.exe -m pip install -r requirements.txt pyinstaller

# 1) PyInstaller 打出运行目录
.\.venv-build\Scripts\pyinstaller.exe --noconfirm dola-pool.spec

# 2) 打包成单文件便携版（输出 dist\dola-pool.exe）
powershell -ExecutionPolicy Bypass -File .\_build_single.ps1

# 3) 打包成安装包（输出 dist\dola-pool-setup.exe）
powershell -ExecutionPolicy Bypass -File .\_build_installer.ps1
```

图标在 `assets\dola-pool.ico`，启动器源码 `bootstrap.cs`，安装器源码 `installer.cs`，卸载器源码 `uninstaller.cs`。
