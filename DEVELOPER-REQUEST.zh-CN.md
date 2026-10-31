# 关于 1.0.0.6 模组安全策略的请求：恢复作者侧的工坊发布通道

- 致：Questing Goose Studio（《深空当铺 / Probably Stolen》开发团队）
- 来自：ProbablyStolenWorkshopUploader 的作者
- 日期：2026-10-31
- 主题：希望为「作者自用的创意工坊上传工具」保留一条受控的发布方式

## 摘要

1.0.0.6 的 “Modding Security Update” 显著收紧了 Mod 对 Steam 的访问，我理解并支持这次更新的安全目标：
阻止 Mod 盗取账号数据、静默发布内容、启动外部程序或夹带可执行载荷。但目前的实现把「作者更新自己的
条目」与「恶意 Mod 静默发布」一并封死：任何在 Mod 内调用创意工坊写入接口的工具都会被扫描器拒绝，
运行时也会被拦截，而且没有可以声明或申请的能力。结果是作者无法再维护已经发布的 Mod。

本文请求一条**受控、可审计、仅限作者本人条目**的官方通道。若短期内无法提供，也请至少在拒绝提示中
说明“作者侧上传已停止支持”，避免玩家误以为 Mod 损坏。

## 现状与复现

- 游戏版本 1.0.0.6，Steam build `26337366`；`Assembly-CSharp.dll` 于 2026-10-31 18:05 更新
  （SHA256 `6398D44AA1675E1F02B63BC668868F970E0F5D3AE5A50F2ACED8D06CA084E3B5`）。
- `ModScanner` 把以下调用归类为 `workshop-publish` 硬标记：`SteamUGC.CreateItem`、
  `StartItemUpdate`、`SetItem*`、`SubmitItemUpdate`、`DeleteItem`、`SubscribeItem`、
  `UnsubscribeItem`、`DownloadItem`，以及 `SteamRemoteStorage` 的发布写入等。
- `ModLoader` 在 `HardFlags.Count > 0` 时于能力检查之前直接拒绝；`<Capabilities>` 无法声明豁免。
- 运行时 `ModSteamGuard.Install()` 对 85 个 Steam 方法和 6 个 `Process.Start` 重载加 Harmony 前缀，
  前缀无条件返回 false，因此即使绕过扫描，实际调用也会失败，并会把该 Mod 标记为 Stopped。
- 我的上传器 0.5.3 在官方扫描器下的结果是：能力 `files, steam, network, native`；11 个硬标记，
  其中 10 个是 `workshop-publish`（`SteamBackend.Create` / `Submit`），1 个是 `process-start`
  （`UploaderUi.OpenUrl` 使用了计算得到的 URL）。
- 游戏自身不包含任何 `SteamUGC` 写调用，也没有发布/上传 API（对 934 个反编译文件检索确认），
  因此没有可替代的官方路径。

复现方式：游戏内控制台命令 `mod-scan <modId>`，或按 manifest 声明的程序集调用
`ModScanner.Scan(paths, names, folder, localFolder: true)`。

## 影响

1. 作者无法更新自己的工坊条目，只能把更新迁到第三方站点或私链；这些渠道缺少 Steam 的订阅、曝光与
   审核，反而更难追踪来源，和这次更新的安全目标相冲突。
2. 用户与作者会转向旧版本客户端、外部上传工具或绕过手段——这些都比游戏内受控接口更难检测。
3. 受影响的不是某一个 Mod，而是所有“作者侧发布/管理”类工具。

## 请求（按优先级）

1. **受控能力**：为 `Local` 来源的 Mod 增加 `workshop-publish` 能力，默认关闭；启用时由玩家看到
   高风险提示并显式确认。允许的操作限定为 `CreateItem`、`StartItemUpdate`、`SetItem*`、
   `SubmitItemUpdate`，禁止 `DeleteItem`、订阅/取消订阅、投票、账号票据等。
2. **已验证作者白名单**：`ModTrustList` 已有 `verified` 机制。可以只对 verified 的作者/条目放行
   `workshop-publish`（或降级为需确认），其余 Mod 维持现状。
3. **官方工具/API**：提供一个独立的作者上传工具或 API（Steam 登录 + 条目归属校验 + AppID 固定），
   我们愿意适配并把现有实现迁移过去。
4. **过渡说明**：若短期不做，请在拒绝提示或公告中写明“作者侧上传暂不支持”，并给出可行渠道。

## 如果采纳，建议的最小安全设计

- 仅 `Local` 来源；仅允许操作当前 SteamID 拥有的条目；AppID 固定为 4348910。
- 每次提交都需要玩家/作者在游戏内显式确认，禁止后台静默提交。
- 禁止删除、订阅、投票、账号票据、进程启动；这些继续作为硬标记。
- 记录审计日志（条目 ID、操作字段、时间、调用 Mod），由 `ModSteamGuard` 校验调用栈归属。
- 能力默认关闭，并在 Mod 管理界面标注“作者工具”类别。

## 联系方式

- Steam / Discord / GitHub：`<待填写>`
- 项目仓库：`<待填写>`
- 可提供：最小复现包、扫描输出、guard 日志，以及 0.5.3 的完整源码。

---

## English summary

Version 1.0.0.6’s security update hard-blocks every mod that calls SteamUGC write APIs
(`CreateItem`, `StartItemUpdate`, `SetItem*`, `SubmitItemUpdate`, …) and additionally guards those
calls at runtime. This is reasonable against malicious mods, but it also removes the only supported,
in-game path for authors to update their own Workshop items, pushing them to external tools, old
builds, or bypasses that are harder to audit.

Request: allow an opt-in `workshop-publish` capability for local mods with explicit user consent
(create/update own items only), or exempt verified authors via `ModTrustList`, or publish an official
upload tool/API. A minimal safety design and reproduction details are included above. We are happy to
adapt our implementation to whatever you prefer.
