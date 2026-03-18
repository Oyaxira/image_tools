# Image Tools

Windows 下的批量图片处理工具，使用 .NET 8 WPF 开发，可发布为单文件 exe。

## 当前功能

- 选择一个文件夹后批量扫描静态图片
- 生成缩略图，输出到原图同目录，文件名追加 `_proc.jpg`
- 同时生成对应的 `.avif` 和 `.webp`
- 支持包含子文件夹
- 支持跳过已存在输出文件
- 支持拖拽文件夹、进度显示、任务取消和重新扫描
- 支持分别为缩略图任务、AVIF / WebP 任务设置过滤正则
- 过滤正则匹配相对路径，并统一使用 `/` 作为分隔符
- 设置会自动保存到本地，下次启动自动恢复
- 设置页支持一键恢复默认值
- 主界面待处理数量按实际任务队列计算，而不是扫描总数
- 不处理 gif

## 输入格式说明

扫描阶段支持以下静态图片格式：

- `.jpg`
- `.jpeg`
- `.png`
- `.bmp`
- `.tif`
- `.tiff`
- `.webp`
- `.avif`

任务阶段的输入规则：

- 缩略图任务只处理原始静态图片：`.jpg`、`.jpeg`、`.png`、`.bmp`、`.tif`、`.tiff`
- AVIF / WebP 任务只处理原始静态图片：`.jpg`、`.jpeg`、`.png`、`.bmp`、`.tif`、`.tiff`
- 已生成的 `.avif`、`.webp` 不会再次作为格式转换输入
- `_proc` 后缀文件可通过默认规则直接排除出缩略图任务

## 输出规则

- 缩略图统一输出 JPEG：`example.png` -> `example_proc.jpg`
- 格式转换：`example.jpg` -> `example.avif` 和 `example.webp`

## 默认设置

- 缩略图最长边：`512`
- AVIF 质量：`55`
- WebP 质量：`82`
- 包含子文件夹：关闭
- 跳过已存在输出文件：开启
- 缩略图默认过滤正则：`(?:index|banner)|_proc\.[^/]+$`
- AVIF / WebP 默认过滤正则：空

说明：

- 缩略图默认过滤正则会排除名称或相对路径中包含 `index`、`banner` 的文件，以及以 `_proc` 结尾的文件
- 如果手动清空缩略图过滤正则并保存，则表示不过滤
- 如果要恢复项目默认过滤规则，请在设置弹窗中点击“恢复默认”后再保存

## 本地配置

- 设置文件保存在 `%LocalAppData%/ImageTools/settings.json`
- 程序启动时优先读取本地配置；如果本地配置不存在，则使用项目默认值

## 使用说明

1. 选择处理目录
2. 如有需要，在设置中调整尺寸、质量、过滤正则和扫描选项
3. 点击“生成缩略图”或“生成 AVIF + WebP”执行任务
4. 日志面板会显示最近事件，主界面会显示两类任务各自的实际待处理数量

## 开发运行

```powershell
dotnet build ImageTools.sln
dotnet run --project .\ImageTools.App\ImageTools.App.csproj
```

## 发布 exe

```powershell
dotnet publish .\ImageTools.App\ImageTools.App.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

发布输出目录：

`ImageTools.App\bin\Release\net8.0-windows\win-x64\publish\`

## 便携绿色版压缩包

发布完成后，可将 publish 目录直接压缩为绿色便携版，并排除 `.pdb` 调试文件：

```powershell
Compress-Archive -Path (Get-ChildItem .\ImageTools.App\bin\Release\net8.0-windows\win-x64\publish -File | Where-Object { $_.Extension -ne '.pdb' } | Select-Object -ExpandProperty FullName) -DestinationPath .\release\ImageTools-win-x64-portable.zip -Force
```

解压后直接运行 `ImageTools.App.exe` 即可。

## GitHub Auto Release

- 已提供 GitHub Actions 工作流：[.github/workflows/release.yml](.github/workflows/release.yml)
- 推送标签 `v*` 时会自动：
	- 执行 `dotnet publish`
	- 生成不含 `.pdb` 的绿色便携目录
	- 压缩为 `ImageTools-win-x64-portable.zip`
	- 创建 GitHub Release 并上传 zip 资产

示例：

```powershell
git tag v1.0.0
git push origin v1.0.0
```

也可以在 GitHub Actions 页面手动运行工作流，并传入一个标签名。
