# 拾光 · 班级通知栏

基于 .NET 10 / ASP.NET Core 的七科学科通知栏，记录“某某同学改错”通知。应用在本机运行，并尝试自动打开浏览器。

## 按操作系统运行

### macOS

使用与你的 Mac 芯片匹配的程序：

- Apple 芯片（M 系列）：`artifacts/publish/osx-arm64/SetRightBlackboardFree`
- Intel 芯片：`artifacts/publish/osx-x64/SetRightBlackboardFree`

在 Terminal 中进入对应文件夹并运行 `./SetRightBlackboardFree`。如果文件夹中有 `启动拾光.command` 启动器，也可以双击它。首次打开时，如果 macOS 阻止启动，可在 Finder 中按住 Control 点击程序并选择“打开”，或前往“系统设置 → 隐私与安全性”允许打开。

### Windows

在 64 位 Windows 上双击运行：

`artifacts/publish/win-x64/SetRightBlackboardFree.exe`

### 打开页面和退出

应用地址为 <http://127.0.0.1:5089>。如果浏览器没有自动打开，请手动访问此地址。退出时在运行窗口按 `Ctrl+C`，或关闭运行窗口。

## 从源码生成可执行文件

发布目录 `artifacts/` 已列在 [.gitignore](./.gitignore) 中，因此其中生成的可执行文件不会提交到 Git。每台电脑可以安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目根目录按对应操作系统生成程序。

### macOS

为 Apple 芯片和 Intel 芯片分别生成版本：

```bash
dotnet publish -c Release -r osx-arm64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o artifacts/publish/osx-arm64
dotnet publish -c Release -r osx-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o artifacts/publish/osx-x64
```

### Windows

在 PowerShell 中运行：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o artifacts/publish/win-x64
```

以上是自包含发布版本，无需另外安装 .NET Runtime。

## 功能与数据

- 按语文、数学、英语、物理、化学、政治、历史查看通知
- 从初始的 67 位同学名单中搜索并选择；也可以随时添加同学
- 新增姓名保存在本机；直接发布名单外姓名的通知时也会自动保存
- 搜索通知内容、同学姓名或学科
- 永久删除通知前会再次确认
- 按星期和时间设置定时语音提醒；删除提醒前会再次确认

通知与同学名单会保留在本机：

- macOS：`~/Library/Application Support/SetRightBlackboardFree/`
- Windows：`%LOCALAPPDATA%\SetRightBlackboardFree\`

目录中以 `notices.json`、`students.json`、`alarms.json` 和 `admin-password.json` 保存通知、名单、提醒和密码校验数据。

首次使用不会预设提醒时间。请在页面中打开“定时提醒”并添加时间点；提醒由应用程序在后台检查，因此可以关闭浏览器，但不能退出应用程序或关闭电脑。Windows 语音播报使用系统语音服务。

## 家长密码保护

- 首次发布通知或修改名单时，先创建至少 8 位的管理员密码。
- 发布、删除、完成通知，以及添加或删除同学，都需要管理员解锁；未解锁时只能浏览和搜索。
- 管理员解锁仅在应用运行期间有效；退出后自动锁定。可从页面顶部“家长设置”修改密码或立即锁定。
- 连续输错 5 次会暂时锁定 1 分钟。
- 密码以带随机盐的 PBKDF2 哈希保存在本机，不保存明文密码。

忘记密码时，先退出应用，再删除对应数据目录中的 `admin-password.json`；下次尝试管理员操作时即可重新设置密码。此操作不会删除通知或同学名单。此保护用于防止未经授权的页面/API 操作，不替代操作系统账户权限：能够直接访问本机应用数据文件的人仍可修改或删除这些文件。
