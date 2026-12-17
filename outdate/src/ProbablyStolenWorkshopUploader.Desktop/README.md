# Probably Stolen 创意工坊上传器（本地版）

游戏 1.0.0.6 的 Modding Security Update 禁止游戏内 Mod 调用 `SteamUGC` 写接口，原来的游戏内
上传器因此无法加载。这个桌面程序是它的替代品：复用原来的本地扫描、草稿、排除规则、暂存包和
`state.xml` 绑定，通过直接 Steam 模式或 **Valve 官方的 SteamCMD** 上传，不注入游戏、不修改游戏文件，也不绕过
任何游戏内的检查。

## 环境

- Windows 10/11，.NET 10 Desktop Runtime；
- SteamCMD（任意目录），并已用拥有《深空当铺》的账号登录过至少一次；
- 首次上传前在 Steam 客户端接受过创意工坊协议。

## 使用

1. 打开程序，在“设置”里填：
   - Mods 目录（例如 `E:\SteamLibrary\steamapps\common\Probably Stolen\Mods`）；
   - `steamcmd.exe` 路径；
   - **Steam 账号名**（只填账号，不填密码）；
   - 可选代理（会以 `HTTP_PROXY` / `HTTPS_PROXY` 传给 SteamCMD）。
2. 在左侧选择 Mod。程序会读取该 Mod 的 `.ps-workshop-uploader/upload.xml` 草稿和
   `state.xml` 绑定，和旧上传器完全兼容。
3. 编辑标题、描述、标签、可见性、封面和更新说明。在“语言”中切换独立草稿；点击“展开编辑”可用可缩放窗口编辑 BBCode。更新说明也可展开，主窗编辑区更高，窗口过矮时可滚动发布信息。封面支持小于 1 MiB 的 PNG、JPEG 和 GIF，暂存时保留原文件。
   - **核验并绑定**：输入工坊 ID（粘贴时自动只保留数字），先通过 Steam 公开接口核验它属于
     AppID 4348910，再绑定；私密条目读不到详情，会要求你确认后绑定。
   - **直接绑定**：不联网、不核验，直接把当前 Mod 绑定到输入的 ID；适合私密条目或离线时使用。
   - **同步远端**：读取已绑定条目的公开描述，确认后替换当前语言的描述并保存草稿（标题、其他语言
     和共享字段不变）。
   - **新建条目**：解除当前绑定，下一次上传会创建新条目；远端条目不会被删除。
4. 在“本次上传”里勾选要提交的项目，然后点“构建预览”。文件列表也可逐项取消勾选，清单和清单声明的程序集必须保留。勾选“Mod 文件”会替换工坊上的整个文件包，取消勾选的文件不会保留在远端包中。
   - 已绑定条目的描述按语言与本地基准比较。未改过的描述默认不勾选，可手动勾选覆盖。旧绑定首次打开、新绑定建立时，以当时已保存的本地草稿为基准；成功提交后才更新该语言的基准。保存草稿或读取远端不会推进基准。
5. 点“上传 / 更新”，确认实际提交的字段和文件数。直接模式等待 Steam 回调；SteamCMD 模式生成 `workshop.vdf` 并打开控制台：
   在控制台里输入密码和 Steam Guard 验证码，等待出现 `Upload finished ... : OK`。
6. 关闭控制台后程序会读取 SteamCMD 的 `logs/workshop_log.txt`，记录条目 ID、内容哈希和逐文件
   基准；下次上传会自动沿用同一个条目。

首次创建条目时 `publishedfileid` 为 0，SteamCMD 会把新 ID 写回 VDF；程序也会把该 ID 保存到
`state.xml`。如果创建结果不确定，可以用“工坊 ID”输入框手动绑定。

## 直接 Steam 模式（实验）

设置里默认勾选“直接 Steam 模式”：

- 用游戏的 AppID `4348910` 和游戏自带的 `steam_api64.dll` 在**游戏外**初始化 Steamworks，
  不再启动 SteamCMD，也不需要每次输入密码 / Steam Guard；
- 设置里的“游戏目录”必须指向包含 `Probably Stolen_Data` 的安装目录（默认
  `E:\SteamLibrary\steamapps\common\Probably Stolen`）。如果 Mods 不在游戏目录下，
  必须手动指定，否则直接模式无法加载 `steam_api64.dll`；
- Steam 必须正在运行，并登录拥有《深空当铺》的账号；
- 它属于社区工具常见的“external uploader”用法，但不是 Valve 授权给第三方 App 的官方方式，
  账号与条目的风险由使用者承担；游戏内的扫描器/`ModSteamGuard` 也不会被修改；
- 取消勾选即回退到 SteamCMD（官方路径）。
- 直接模式初始化失败时程序会显示具体原因，**不会**悄悄转去 SteamCMD 再要求账号密码。

私密条目：直接模式可以读取和更新自己账号下的私密条目；SteamCMD 需要账号登录，
公开 Web API 读不到私密条目。所以私密条目的“同步远端 / 上传”请保持直接模式开启。

## 与旧上传器的关系

- 共用 `Core` 源码：`ProjectStore`、`PackageBuilder`、`Models`；
- 共用项目目录里的 `upload.xml`、`state.xml` 及其 `.bak`；
- 直接 Steam 模式允许只更新封面或描述等发布信息；当前上传器的 SteamCMD 模式需要勾选“Mod 文件”；
- 一次上传只提交当前选择的语言；标签必须属于该游戏的工坊标签列表。

## 启动与记录目录

解包后双击 `Start.cmd`，会使用同目录的 `data` 保存设置和日志。直接运行 exe 则默认使用
`%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop`；显式设置 `PSWU_DATA_ROOT` 可覆盖。`Start.cmd` 通过已安装的 .NET 10 直接运行程序；若需要保留控制台查看启动错误，用 `Start-dotnet.cmd`。
Steam App ID 随程序发布，正常启动不需要回写程序目录。

正常情况下草稿与绑定写回 Mod 目录的 `.ps-workshop-uploader`，与旧上传器完全兼容。

如果该目录不可写（只读 Steam 库、权限，或程序被 DSH/沙箱/文件预览器启动），程序会自动改用：

1. `%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop\records\<ModID>`；或
2. 如果上面也不可写，则用 exe 所在目录的 `data\records\<ModID>`。

首次启用本地记录时会把现有的 `upload.xml` / `state.xml` 复制过去，旧草稿和绑定仍能载入；
之后的修改只保存在本地记录里，**不会同步回 Mod 目录，也不会被游戏内旧上传器看到**。
想继续与旧上传器共用记录，请关闭程序后从 Windows 资源管理器直接双击 exe，不要在 DSH/预览器里启动。

启动与写入诊断写在 `%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop\app.log`
（含当前用户、是否提权、exe 路径与 Mods 目录；设置 `PSWU_DATA_ROOT` 时写在该目录）。

## 已知限制

- SteamCMD 的网络不稳定时可能报 `Timeout uploading manifest`；请检查代理后重试。
- “核验并绑定 / 同步远端”在直接 Steam 模式下用 SteamUGC 查询，**自己账号下的私密条目也能读**；
  未启用直接模式时走公开 Web API，只能读取公开条目。
- 直接模式失败时不会自动切换到 SteamCMD；要使用 SteamCMD 请手动取消“直接 Steam 模式”。
- Steam 对同一个工坊条目的更新有频率限制。连续重试会收到
  `k_EResultAccessDenied` 或长时间无回调；请等待 5–10 分钟再试，不要连点上传。
- 程序出错时会写日志到 `%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop\crash.log`
  （设置了 `PSWU_DATA_ROOT` 时写在该目录），可附日志反馈。
- 描述里的换行会写成 VDF 的 `\n` 转义；如果 Steam 页面显示成字面 `\n`，请反馈。
- 不保存密码、Steam Guard 或登录令牌；SteamCMD 的登录交互全部在控制台完成。

## 构建

```powershell
dotnet build src\ProbablyStolenWorkshopUploader.Desktop\ProbablyStolenWorkshopUploader.Desktop.csproj -c Release
```

构建会引用游戏 `Managed\com.rlabrecque.steamworks.net.dll`（默认 `E:\SteamLibrary\steamapps\common\Probably Stolen`，
其他路径用 `-p:GameDir="游戏目录"`）。运行时直接模式从游戏的 `Probably Stolen_Data\Plugins\x86_64` 加载
`steam_api64.dll`，不复制、不修改游戏文件。

无 SteamCMD 时可用 `--smoke` 做自检：扫描 Mods 目录、构建一个暂存包并生成 VDF，结果写到
`%LOCALAPPDATA%\ProbablyStolenWorkshopUploaderDesktop\smoke.txt`。设置环境变量
`PSWU_DATA_ROOT` 可把设置与暂存目录改到别处（便携或测试用）。

## 许可

AGPL-3.0，见仓库根目录 `LICENSE`。
