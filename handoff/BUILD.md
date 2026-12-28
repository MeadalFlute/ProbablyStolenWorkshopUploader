# 构建与验证命令

环境：Windows + .NET SDK 10。仓库根目录执行。

---

## 1. 编译

```bash
dotnet build src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj -c Release
```

产物：`src/ProbablyStolenWorkshopUploader.Studio/bin/Release/net10.0-windows/`

同时编译共享内核的另一位消费者（退役的游戏内 mod 版），确认 `#if DESKTOP` 分支没写坏：

```bash
dotnet build outdate/src/ProbablyStolenWorkshopUploader/ProbablyStolenWorkshopUploader.csproj -c Release
```

---

## 2. 测试

三套，都是控制台程序，最后一行是 `N/N passed`，退出码非 0 表示有失败。

```bash
dotnet run --project tests/UploaderTests          -c Release   # 72 项：清单、打包、绑定、上传状态机、记录格式
dotnet run --project tests/UploaderInputTests     -c Release   # 10 项：输入适配、撤销历史
dotnet run --project tests/UploaderRecoveryTests  -c Release   # 10 项：故障恢复与热键
```

测试工程用 `<Compile Include="..\..\src\Core\*.cs" />` 直接引用源码，
另外把只属于旧 mod 版的几个文件（`TagCatalog`、`DescriptionImport`、`BbCodeEditing` 等）
从 `outdate/src/` 链接进来——移动那些文件时记得同步改 csproj。

程序自带离线自检（覆盖解析器、渲染、差异、Markdown、导航、扫描、记录格式）：

```bash
# 框架依赖构建也可以用 dotnet 运行托管程序集
dotnet src\ProbablyStolenWorkshopUploader.Studio\bin\Release\net10.0-windows\ProbablyStolenWorkshopUploader.Studio.dll --self-test
```

---

## 3. 出包

### 框架依赖版（约 4 MB，需要 .NET 10 桌面运行时）

```bash
dotnet publish src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj \
  -c Release -o out/studio-1.1.7
```

### 单文件便携版（约 68 MB，双击即用）

```bash
dotnet publish src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o out/studio-1.1.7-portable
```

### 出包后必须手动补的文件

`dotnet publish` 会带上 `Start.cmd` 和 `steam_api64.dll`（见 csproj），但不含给用户的说明与许可，
每次从上一版目录复制过来再更新：

```
README.md              给用户的版本说明（版本号、修了什么）
LICENSE                AGPL-3.0 许可正文
THIRD-PARTY-NOTICES.md 第三方组件与参考实现声明
```

`Start.cmd` 与 `steam_api64.dll` 必须与 EXE 同目录，由构建从程序目录复制，主机需保持 `GameDir` 可读。

截图可以重新生成：

```bash
%TEMP%\ProbablyStolenWorkshopUploader.Studio.exe --ui-shot %TEMP%\shot.png --theme dark --page files --wait 800
# 长表单要滚动才能截到下半部分：
%TEMP%\ProbablyStolenWorkshopUploader.Studio.exe --ui-shot %TEMP%\shot.png --page settings --scroll 320
# 弹窗回归：--dialog backup / newbackup / identical / saved
%TEMP%\ProbablyStolenWorkshopUploader.Studio.exe --ui-shot %TEMP%\shot.png --dialog backup
```

扫描出问题时不用开界面：

```bash
%TEMP%\ProbablyStolenWorkshopUploader.Studio.exe --scan "E:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\DiceCore"
```

### GitHub Release 资产

发布资产与 `v1.1.6` 的命名约定一致：

```
WorkshopStudio-1.1.7-win-x64-portable.zip
WorkshopStudio-1.1.7-win-x64-framework-dependent.zip
SHA256SUMS.txt
```

zip 内文件直接位于根目录，不含 `.pdb`、日志或 `data/`；两个包都要带上 `README.md`、`Start.cmd`、
`steam_api64.dll`、`LICENSE`、`THIRD-PARTY-NOTICES.md`。`SHA256SUMS.txt` 写两个 zip 的小写十六进制
SHA-256（两空格后接文件名）。上传前把两个 zip 各解压到 `%TEMP%` 的独立目录，分别运行
`--self-test` 和一次 `--ui-shot` 冒烟。

---

## 4. 版本号

只改一处：`src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj` 里的 `<Version>`。
它会进程序集信息，界面「关于」读的就是它。

`--steam-check [工坊 ID]` 用当前游戏档案连接 Steam；传入 ID 时会只读核对该条目的游戏和所有权。
`--review "<STS2 Mod 目录>"` 读取本地上传回执，并查询该版本的 Mega Crit 状态；不会发布或修改记录。
Steam 初始化按游戏生成自己的 AppID 文件。构建时如果游戏 SDK 位于另一处，可以用
`-p:GameDir=<Probably Stolen 安装目录>`，必要时用 `-p:SteamNativePath=<配套 steam_api64.dll>`。
托管 DLL 与原生 DLL 必须用同一套 Steamworks 接口版本。

---

## 5. 发布目录约定

```
out/
  studio-1.1.7/            框架依赖版（当前）
  studio-1.1.7-portable/   单文件便携版（当前）
outdate/builds/            历史版本，回滚时才用
```

新版本出包后，把 `out/` 里的旧版本整个移进 `outdate/builds/`，保持 `out/` 只有当前版本。

---

## 6. 常见构建问题

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| `CS2001 未能找到源文件 …src\ProbablyStolenWorkshopUploader\…` | 目录重构后 csproj 还指向旧路径 | 把 `src\` 改成 `outdate\src\`（mod 版专属文件）或 `src\Core\`（共享内核） |
| `CS0234 命名空间 System.Text.Json 不存在` | 在共享内核里用了桌面专属 API，而 mod 版目标 `netstandard2.1` | 用 `#if DESKTOP` 包起来，并提供 `#else` 兜底实现 |
| `NU1900 无法加载源 https://api.nuget.org/…` | 离线或代理未配置 | 警告，不影响编译；首次还原需要能访问 nuget |
| 运行 exe 退出码 5 | 沙箱禁止直接执行工作区内的可执行文件 | 复制到 `%TEMP%` 再运行 |
