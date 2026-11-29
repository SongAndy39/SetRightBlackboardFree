# 拾光 · 班级通知栏

基于 .NET 10 / ASP.NET Core 的七科学科通知栏，记录“某某同学改错”通知。启动后会自动打开浏览器。

## 运行

下载与你的电脑对应的版本并运行：

- macOS Apple 芯片：打开 `artifacts/publish/osx-arm64` 文件夹，双击 `启动拾光.command`。
- macOS Intel：打开 `artifacts/publish/osx-x64` 文件夹，双击 `启动拾光.command`。
- Windows 64 位：双击 `artifacts/publish/win-x64/SetRightBlackboardFree.exe`。

macOS 首次启动时，如果系统提示无法确认开发者身份，在“系统设置 → 隐私与安全性”中允许打开。也可以右键点击 `.command` 文件，选择“打开”。

应用会在本机 `http://127.0.0.1:5089` 提供界面并尝试自动打开浏览器。如果浏览器没有自动打开，请手动访问这个地址。退出时在运行窗口按 `Ctrl+C`。

## 使用功能

- 按语文、数学、英语、物理、化学、政治、历史查看通知
- 从已提供的班级名单搜索并选择同学，发布“某某同学改错”通知
- 随时添加新同学；名单会保存在本机，并在下次启动时保留
- 输入未在名单中的姓名发布通知时，也会自动保存到名单
- 搜索通知内容、同学姓名或学科
- 永久删除通知（删除前会再次确认）
- 通知保存在本机，关闭并重新打开应用后仍然保留

通知和同学名单保存在当前用户的应用数据目录下 `SetRightBlackboardFree/notices.json` 和 `SetRightBlackboardFree/students.json`。
初始名单包含提供的 67 位同学（忽略空项）；可以在首页点“添加同学”，或在通知表单里边填写边添加。名单会保留重复检查，发布通知时输入的新姓名也会自动保存。

## 从源码生成可执行文件

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目目录运行：

```bash
dotnet publish -c Release -r osx-arm64 --self-contained true -o artifacts/publish/osx-arm64
dotnet publish -c Release -r osx-x64 --self-contained true -o artifacts/publish/osx-x64
dotnet publish -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
cp scripts/start-macos.command artifacts/publish/osx-arm64/启动拾光.command
cp scripts/start-macos.command artifacts/publish/osx-x64/启动拾光.command
chmod +x artifacts/publish/osx-arm64/启动拾光.command artifacts/publish/osx-x64/启动拾光.command
```

无需另外安装 .NET Runtime。学科通知通过本地 API 管理，无需数据库、外部 API 或额外 NuGet 包。
