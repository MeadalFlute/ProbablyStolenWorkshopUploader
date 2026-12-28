# Handoff · Workshop Studio

交接说明。这里只放「怎么接手这个仓库」需要知道的东西，产品说明在  
`out/studio-1.1.7/README.md`，旧 mod 版的历史资料在 `outdate/`。

最后更新：2026-12-28 · 版本 **1.1.7**

---

## 一、这个仓库是什么

`D:\Program\GameProject\ProbablyStolen\ProbablyStolenWorkshopUploader` 里其实有两代东西：

| 目录          | 是什么                                    | 状态   |
| ----------- | -------------------------------------- | ---- |
| `src/`      | **当前在做的独立程序**（WPF 桌面版 Workshop Studio） | 活跃开发 |
| `src/Core/` | 与界面无关的共享内核（清单、打包、上传会话、文案）              | 两边共用 |
| `out/`      | 当前版本的构建产物（框架依赖版 + 单文件便携版）              | 只放最新 |
| `tests/`    | 三套离线测试（主流程 / 输入适配 / 故障恢复）              | 全绿   |
| `outdate/`  | **已退役的游戏内 mod 版**、旧 desktop 原型、历史构建    | 只读存档 |
| `handoff/`  | 本目录                                    | 交接文档 |

`src/Core/` 被两边同时编译：游戏内 mod 目标 `netstandard2.1`（没有 `System.Text.Json`），  
桌面版目标 `net10.0-windows`。所以 Core 里凡是依赖 JSON 的代码都用 `#if DESKTOP` 包起来，  
新增共享文件时别破坏 mod 版的编译。

---

## 二、一分钟上手

```bash
# 编译当前程序
dotnet build src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj -c Release

# 跑三套测试（都是控制台程序，输出 PASS/FAIL）
dotnet run --project tests/UploaderTests -c Release
dotnet run --project tests/UploaderInputTests -c Release
dotnet run --project tests/UploaderRecoveryTests -c Release

# 出包：框架依赖版（约 4 MB）
dotnet publish src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj \
  -c Release -o out/studio-<版本>

# 出包：单文件便携版（约 68 MB）
dotnet publish src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o out/studio-<版本>-portable
```

出包后别忘了把 `README.md`、`说明.txt`、`screenshot-*.png` 一起放进目录——它们不在编译输出里。  
更细的参数说明见 `BUILD.md`。

> 沙箱里跑 exe 会拿到 exit code 5（工作区内的可执行文件被拒）。要验证程序行为，  
> 先把发布目录复制到 `%TEMP%` 再运行。

---

## 三、代码地图

```
src/Core/                          共享内核（无界面）
  Models.cs                        清单、草稿、绑定、上传计划等模型
  ProjectStore.cs                  manifest 读取、记录读写、路径安全
  PackageBuilder.cs                扫描 → 暂存 → 指纹 → 文件对比
  UploadSession.cs                 上传状态机（AppID 是可变的静态量）
  TextTemplates.cs                 描述模板
  ExcludePresets.cs                排除规则预设

src/ProbablyStolenWorkshopUploader.Studio/
  App.xaml(.cs)                    启动、命令行开关、单实例保护、崩溃记录
  ShellWindow.xaml(.cs)            外壳：侧栏、游戏切换、页面宿主、关闭流程
  ShellWindow.Backups.cs           备份管理弹窗（搜索 / 筛选 / 比对 / 恢复 / 清理）
  SelfTest.cs                      --self-test 的全部检查项
  Services/
    StudioSettings.cs              设置读写（含原子替换重试）、多游戏档案
    StudioLog.cs                   日志（多进程安全追加 + 落盘兜底）
    BackupStore.cs                 备份标记 / 索引 / 去重与分层清理算法
    UrlLauncher.cs                 浏览器打开（含管理员 Edge 实例规避）
    RecordRedirect.cs              记录目录选址与旧目录迁移
    SingleInstance.cs              命名互斥量，保证只有一个窗口
    SteamService.cs                直接 Steamworks 会话（懒连接、按 AppID 重建）
    SteamCmdUploader.cs            SteamCMD 兜底上传
    SteamWeb.cs                    公开 Web API 读远端
    GameLocator.cs                 找游戏目录 / mods 目录 / steam_api64.dll
  ViewModels/Workspace.cs          单次编辑会话的全部状态与错误文案
  Views/                           六个页面 + 设置页
  Theme/                           配色与控件模板（全部圆角矩形，无 Ellipse）

outdate/src/                       已退役：游戏内 mod 版 + 旧 desktop 原型
outdate/builds/                    历史构建产物（只在本机保留，已忽略；1.0.0 / 1.1.0 / 1.1.1 / desktop-* / 探针工具）
```

---

## 四、当前状态

**能用**：多游戏档案、扫描与文件清单、描述/BBCode 编辑与预览、标签、字段级差异判定、  
STS2 记录格式互通、自检与三套测试、便携版出包。

**扫描失败先跑这个**（不用开界面，直接看到异常）：

```bash
out\studio-1.1.7\ProbablyStolenWorkshopUploader.Studio.exe --scan "E:\…\mods\DiceCore"
```

成功打印「N 个文件 · 字节数 · 暂存路径」，失败打印类型 / HResult / 消息 / 调用栈。
暂存目录按 **配置路径 → `%TEMP%\PSWorkshopStaging` → 程序目录\staging** 依次探测，
所以低完整性级别、云同步占位、盘符掉线这类「目录写不进去」的问题不会再让扫描整体失败。

**没验证过**：真实上传链路（`SteamService.UploadAsync`、`SteamCmdUploader`）只做过代码审查和  
草稿打包验证，没在真机上跑完整发布。要动这块，先在私有测试条目（AppID 3830799497）上试。

**已知环境限制**：本机沙箱屏蔽 `api.steampowered.com`，所以 `--remote <id>` 会超时返回「已取消」；  
远端读取走 Steamworks 的路径是通的。

---

## 五、踩过的坑（别再踩一次）

1. **扫描误用发布规则**——扫描只该打包，发布前的「必须有标题 / 上次新建未确认」不能拦住扫描，  
   否则界面永远停在「扫描失败」。1.1.1 已修，别再合并回去。
2. **记录格式按「有没有记录文件夹」猜**——必须按清单判断（`manifest.xml` → PS，`*.json` → STS2），  
   否则 STS2 项目会被塞进 `.ps-workshop-uploader`，读出的 `upload.xml` 直接判为非法。
3. **多个窗口抢同一份状态**——设置、暂存目录、记录文件都是全局共享的，第二个窗口会让第一个  
   报「文件被占用」。1.1.2 加了命名互斥量，别再提供「开多个窗口对比」之类的功能。
4. **`async void` 关闭流程**——窗口先 `e.Cancel = true` 再在续体里 `Close()`，  
   期间任何一次重复点击都会让窗口真的关掉，续体随后抛  
   `在窗口关闭期间，无法将可见性设置为可见`。改关闭逻辑时务必保住 `closing` / `closed` 两个标志。
5. **日志静默失败**——`catch { }` 吞掉写入异常时，用户看到的是「什么都没发生」。  
   现在写不进去会落到 `<程序目录>\logs\`，并且多进程用 `FileShare.ReadWrite` 追加。
6. **`Core` 的双目标编译**——`netstandard2.1` 没有 `System.Text.Json`、没有 `File.Replace` 之外的新 API，  
   共享文件新增依赖前先确认 mod 版还能编译（`outdate/src/ProbablyStolenWorkshopUploader`）。

---

## 六、下一步建议（按优先级）

1. **真机跑一次完整发布**：用私有条目验证 新建 → 传内容 → 传封面 → 提交 → 校验回执 全链路。
2. **暂存目录清理**：`%LOCALAPPDATA%\...\staging` 会累积历史 GUID 目录，可在启动时清理超过 N 天的。
3. **outdate 瘦身**：`outdate/builds/` 里几份 68 MB 的便携版占空间，确认不需要回滚后可以只留最近两版。
4. **多游戏档案导入导出**：换机器时要手填目录，导出一份 JSON 会方便很多。
5. **完整性级别自检**：现在只能靠「不可写」间接发现低完整性目录，可以在诊断报告里直接读出
   integrity label（`GetNamedSecurityInfo` + `LABEL_SECURITY_INFORMATION`），并在扫描失败时给出确切命令。

---

## 七、数据与日志在哪

| 内容         | 路径                                                                   |
| ---------- | -------------------------------------------------------------------- |
| 全局设置       | `%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop\settings.json` |
| 日志         | 同目录 `studio.log`（写不进去时 → `<程序目录>\logs\studio.log`）                   |
| 崩溃记录       | 同目录 `crash.log`                                                      |
| 暂存目录       | 同目录 `staging\`（设置里可改）                                                |
| 记录不可写时的备份  | 同目录 `records\<ModId>\`                                               |
| 每个 Mod 的记录 | `<Mod 目录>\.ps-workshop-uploader\` 或 `.sts2-workshop-uploader\`       |
