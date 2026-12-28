# Workshop Studio

面向 Windows 的本地创意工坊发布工具（WPF / .NET 10）。支持多个游戏，用 Steamworks 或 SteamCMD 在游戏进程之外发布内容，因此不受游戏内 mod 发布限制。

## 能做什么

- **多游戏档案**：内置《深空当铺》（Probably Stolen）档案，也可以添加《杀戮尖塔 2》等其它游戏：选 Mods 目录，必要时补填创意工坊 AppID。
- **六个工作页**：概览、描述、更新说明、文件、标签、发布。逐字段决定本次提交什么，默认只勾选真正改过的字段。
- **不覆盖远端的新内容**：以远端快照和上次发布快照为基准做字段级比较；远端描述比本地记录更新时锁定为不提交，需要你核对差异或同步远端版本。
- **STS2 文案互通**：直接读写 STS2 上传器的 `.sts2-workshop-uploader` 记录格式；描述与更新说明的主编辑器是 BBCode，「文案与备份」菜单可编辑 Markdown、双向转换、备份与恢复。
- **备份管理**：搜索名称 / 范围 / 摘要，按类型、时间、格式筛选，选中任意备份即可预览与当前版本的逐行差异；自动备份有标记并按时间分层清理，手动备份可自定义名称且不会被自动清理。内容相同的备份不会重复保存。
- **工坊审核查询**：STS2 通过 Mega Crit 查询上次上传文件版本的审核状态；其它游戏（如 Probably Stolen）结合 Steamworks 所有者视图与匿名 Web API 可见性，区分已公开、审核中、未公开（私密/仅好友）与封禁等状态。
- **打包与上传**：可取消勾选内容包里的文件、自定义排除规则；支持只改描述、只改封面或只改标签等局部更新，扫描失败时给出原因与建议。
- **离线验证**：三套离线测试和程序自带的 `--self-test`，另有扫描、审核查询等诊断命令行。

## 快速开始

**直接用现成版本**：运行 `out\studio-1.1.7-portable\ProbablyStolenWorkshopUploader.Studio.exe`（本地构建产物，免装 .NET；请把同目录的 `steam_api64.dll` 留在 EXE 旁边，并先启动、登录 Steam）。

**从源码构建**（Windows + .NET SDK 10）：

```bash
dotnet build src/ProbablyStolenWorkshopUploader.Studio/ProbablyStolenWorkshopUploader.Studio.csproj -c Release
```

**运行离线测试**（三套控制台程序，末行给出通过数，退出码非 0 即有失败）：

```bash
dotnet run --project tests/UploaderTests -c Release          # 72 项：清单、打包、绑定、上传状态机、记录格式
dotnet run --project tests/UploaderInputTests -c Release     # 10 项：输入适配、撤销历史
dotnet run --project tests/UploaderRecoveryTests -c Release  # 10 项：故障恢复与热键
```

更细的出包、自检与诊断命令见 [`handoff/BUILD.md`](handoff/BUILD.md)。

## 仓库结构

| 路径 | 内容 |
| --- | --- |
| `src/Core/` | 与界面无关的共享内核：模型、清单与记录读写、打包、上传状态机、文案模板、排除预设 |
| `src/ProbablyStolenWorkshopUploader.Studio/` | 当前的桌面程序：界面、视图模型、Steam / SteamCMD 服务、BBCode 与 Markdown、自检 |
| `tests/` | 三套离线测试（主流程 / 输入适配 / 故障恢复） |
| `handoff/` | 接手仓库的说明与构建命令 |
| `outdate/` | 已退役的游戏内 mod 版、早期 desktop 原型、旧文档与历史资料 |
| `out/` | 本地构建产物（已在 `.gitignore` 中，不随仓库分发） |

## 文档导航

| 想知道 | 看这里 |
| --- | --- |
| 仓库怎么接手、代码从哪看起 | [`handoff/README.md`](handoff/README.md) |
| 怎么编译、自检、出包与发布 | [`handoff/BUILD.md`](handoff/BUILD.md) |
| 用户拿到的版本里怎么说 | 出包目录里的 `README.md`，例如 `out/studio-1.1.7-portable/README.md`（本地构建产物，不在 Git 中） |
| 已退役的游戏内 mod 版与历史资料 | [`outdate/README.md`](outdate/README.md) |
| 第三方组件与参考实现 | [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) |

## STS2 文案与审核

- 「描述」与「更新说明」页的主编辑器使用 BBCode，Studio 发布读取项目记录里的 `studio-draft.json`。点「文案与备份」可打开 Markdown 原稿、双向转换或恢复：描述可以分别操作当前语言和 STS2 默认文案，更新说明由所有语言共用。
- 保存、切换语言或发布 Studio 草稿不会写入 STS2 的 `.md`；只有你在该菜单里编辑、导出或恢复 Markdown 时才会写入目标文件。手动同步会先备份被替换的版本，也可以恢复历史版本或旧版留下的 `.md.bak`。备份位于项目记录目录的 `history/markdown` 与 `history/bbcode`。
- 已绑定的 Mod 可在「概览 → 工坊审核」查询：STS2 按上次上传的文件版本向 Mega Crit 查询，审核中、通过、未通过、尚未收到结果和查询失败分别显示，支持读取原 STS2 上传器保存的回执；仅改标题或描述不会改变所查的版本。其它游戏（如 Probably Stolen）对比 Steamworks 所有者视图与匿名 Web API：公开且匿名可见为「已公开」，设为公开但匿名查不到为「审核中」，私密/仅好友/未列出分别提示，封禁与开发者采纳标记优先显示；无法核对时显示「审核状态未知」。

## 1.1.7 修复与改进

- Mod 扫描会深入中间包装目录（最多 5 层），`{Mod 名}\{中间目录}\{manifest.xml}` 这类解压结构也能识别；记录目录、`.git`、`bin`、`obj` 等自动跳过。
- 「同步远端」会读取 Steam 支持的所有语言并同步全部有译文的文本，跳过仅返回英文回退的语言；替换前备份本地文案，并在提示中写明「已备份本地文案」。
- 「远端有新内容」的判定与描述比对保持一致：标题单独变化不再误报描述冲突，刷新也不会在冲突未解决时提前推进远端基线。两侧内容完全一致时改为弹出可手动关闭的小提示窗。
- 通过桌面外壳打开网页；检测到管理员权限的 Edge 实例时使用独立配置目录启动链接，避开「现有实例正在以提升的权限运行」死循环。
- `Ctrl+S` / `Ctrl+Shift+S` 保存草稿后显示「已保存」提示；保存失败时显示错误提示。
- 「备份管理」取代旧的历史/导入列表：支持搜索与类型 / 时间 / 格式筛选，选中备份显示与当前版本的逐行差异，可恢复、删除、新建手动备份或立即清理旧自动备份。内容未变化的备份不再重复保存；手动备份若与已有自动备份内容相同，会直接把旧备份标记为手动备份并采用新名称。
- 自动备份清理策略：保留最近 24 小时，其后 7 天按每天一份、30 天内按每周一份、更早按每月一份抽稀，并受设置里的保留上限约束；手动备份永不自动删除。
- 发布前复核（1.1.7 定稿）：同步远端前会先保存当前草稿并确认本地文案备份成功，否则不覆盖；从备份恢复会一并恢复所存的标题。备份索引损坏或不可写时不会再把手动备份当作自动备份清理；「不保留」设置会真正停用自动文案备份。
- 「同步远端」的英文回退检测对全语言刷新和发布前单语言核对使用同一规则；只返回英文、缺少英文对照或查询失败的语言不会被当作译文写入或用于锁发布。重新绑定工坊条目会清空旧条目的远端缓存。

## 常用命令行

```text
--self-test                      离线自检（解析、渲染、差异、Markdown、扫描与记录格式等）
--scan <目录>                    真实扫描一次，打印清单、暂存目录，或失败的完整异常
--steam-check [工坊条目 ID]      连接 Steam 只读检查，不发布、不修改记录
--review <STS2 Mod 目录>         只读本地回执并查询该版本的 Mega Crit 审核状态
--remote <工坊 ID>               通过公开 Web API 读取条目
--ui-shot <png> [--page ...]     界面回归截图（可配 --theme / --wait / --scroll）
```

## 状态与限制

- 三套离线测试和 `--self-test` 不需要游戏进程。扫描、打包、文案与界面已经过多轮本地验证。
- **真实上传链路尚未在真机上完整跑通**：`SteamService.UploadAsync` 与 `SteamCmdUploader` 目前只有代码审查和草稿打包验证。要动这部分，先在私有测试条目上验证完整发布。
- 直接 Steam 模式要求 Steam 客户端正在运行，且当前登录账号拥有对应游戏；否则读取会退回公开 Web API，上传回退 SteamCMD。
- 游戏内 mod 版自游戏 1.0.0.6 起已被游戏限制，无法加载或发布。请使用当前的独立桌面程序，旧版资料仅作存档。

## 许可

[AGPL-3.0](LICENSE)。第三方组件声明见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)。游戏、Unity、Steamworks.NET 等运行库由玩家自己的游戏安装提供，不随仓库或发布包分发。
