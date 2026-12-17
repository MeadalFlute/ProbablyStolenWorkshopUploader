# 请求：为作者恢复受控的创意工坊发布通道

致 Questing Goose Studio　|　2026-10-31　|　ProbablyStolenWorkshopUploader 作者

1.0.0.6 的 Modding Security Update 阻止 Mod 调用创意工坊写入接口。它确实挡住了恶意 Mod，但也让作者
无法在游戏内更新自己的条目；我的上传器因此无法加载。不过 Valve 的 SteamCMD 仍能在游戏外完成同样的
上传（作者已实测），所以这次收紧主要影响的是便利性与可审计性。

## 技术事实

- `SteamUGC.CreateItem`、`StartItemUpdate`、`SetItem*`、`SubmitItemUpdate` 等被 `ModScanner` 记为
  `workshop-publish` 硬标记；`<Capabilities>` 无法声明豁免，运行时 `ModSteamGuard` 也会拦截。
- 对 0.5.3 的实际扫描结果：能力 `files, steam, network, native`；10 个 `workshop-publish`
  （`SteamBackend.Create` / `Submit`）加 1 个 `process-start`（计算得到的 URL）。
- 游戏自身没有发布 API，也没有 SteamUGC 写调用；但 Valve 的 SteamCMD `workshop_build_item` 仍可在
  游戏外上传（作者已实测创建条目）。因此现状挡住了游戏内的便利工具，却没有挡住外部上传。

## 影响

作者被迫改用 SteamCMD、旧版本客户端或第三方工具；游戏内上传器无法使用。这些外部流程更难审计，
安全收益有限，却把作者推离了游戏内可控的界面。

## 请求（任一即可）

1. 为 `Local` 来源 Mod 增加默认关闭的 `workshop-publish` 能力：玩家显式确认，仅允许创建/更新
   自己的条目。
2. 对 `ModTrustList` 中 verified 的作者或条目放行该硬标记。
3. 提供官方上传工具或 API，我们愿意迁移。

## 联系方式

`<待填写>`

---

**English:** version 1.0.0.6 hard-blocks mods that call SteamUGC write APIs, which removes the only
in-game way for authors to update their own items. Valve's SteamCMD still uploads externally (verified),
so the change mainly hurts convenience and auditability rather than stopping publication. Please allow an
opt-in `workshop-publish` capability for local mods (own items only, explicit user consent), exempt
verified authors, or provide an official in-game upload path. Scan output and a minimal reproduction are
available on request.
