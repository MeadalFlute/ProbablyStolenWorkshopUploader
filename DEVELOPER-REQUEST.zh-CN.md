# 请求：为作者恢复受控的创意工坊发布通道

致 Questing Goose Studio　|　2026-10-31　|　ProbablyStolenWorkshopUploader 作者

1.0.0.6 的 Modding Security Update 阻止 Mod 调用创意工坊写入接口。这挡住了恶意 Mod，也一并切断了
作者更新自己条目的唯一游戏内途径；我的上传器因此无法加载。

## 技术事实

- `SteamUGC.CreateItem`、`StartItemUpdate`、`SetItem*`、`SubmitItemUpdate` 等被 `ModScanner` 记为
  `workshop-publish` 硬标记；`<Capabilities>` 无法声明豁免，运行时 `ModSteamGuard` 也会拦截。
- 对 0.5.3 的实际扫描结果：能力 `files, steam, network, native`；10 个 `workshop-publish`
  （`SteamBackend.Create` / `Submit`）加 1 个 `process-start`（计算得到的 URL）。
- 游戏自身没有发布 API，也没有 SteamUGC 写调用，因此没有官方替代路径。

## 影响

作者只能转向旧版本客户端、外部上传工具或第三方站点；这些更难审计，与本次更新的安全目标相反。

## 请求（任一即可）

1. 为 `Local` 来源 Mod 增加默认关闭的 `workshop-publish` 能力：玩家显式确认，仅允许创建/更新
   自己的条目。
2. 对 `ModTrustList` 中 verified 的作者或条目放行该硬标记。
3. 提供官方上传工具或 API，我们愿意迁移。

## 联系方式

`<待填写>`

---

**English:** version 1.0.0.6 hard-blocks mods that call SteamUGC write APIs, which also removes the
only in-game way for authors to update their own items. Please allow an opt-in `workshop-publish`
capability for local mods (own items only, explicit user consent), exempt verified authors, or provide
an official upload tool/API. Scan output and a minimal reproduction are available on request.
