# outdate — 已退役的东西

这个目录是存档，不是开发目标。当前在做的独立程序在仓库根目录的 `src/`，交接说明在 `handoff/`。

```
outdate/
  src/ProbablyStolenWorkshopUploader/          游戏内 mod 版（已停止维护）
  src/ProbablyStolenWorkshopUploader.Desktop/  最早的 desktop 原型（被 Studio 取代）
  builds/                                      历史构建产物，只留在本机供回滚（已忽略，不入库）
  docs/  packages/  scripts/                   旧版的文档、打包与脚本
  manifest.xml  workshop-cover.png             mod 版自己的清单与封面
```

## 为什么退役

游戏 1.0.0.6 的 Modding Security Update 把 Mod 调用创意工坊写入接口
（`CreateItem` / `StartItemUpdate` / `SetItem*` / `SubmitItemUpdate`）标记为 `workshop-publish`
硬性限制：扫描器拒绝加载，运行时 `ModSteamGuard` 还会拦截。所以游戏内 mod 版无法再加载，
也不能发布或更新任何工坊条目。详见 [README.mod.md](README.mod.md) / [README.en.md](README.en.md)。

现在的做法是独立桌面程序（Workshop Studio）：不在游戏进程里跑，用 Steamworks / SteamCMD
发布，不受那条限制。

## 还留着干什么

1. **共享内核的另一位消费者**。`src/Core/` 里的文件同时被 mod 版（`netstandard2.1`）和桌面版
   （`net10.0-windows`）编译，改 Core 时用它验证 `#if DESKTOP` 分支没写坏：

   ```bash
   dotnet build outdate/src/ProbablyStolenWorkshopUploader/ProbablyStolenWorkshopUploader.csproj -c Release
   ```

2. **测试的素材来源**。`tests/UploaderTests` 会从 `outdate/src/ProbablyStolenWorkshopUploader/Core/`
   链接 `TagCatalog.cs`、`CommunityTagCatalog.cs`、`DescriptionImport.cs`、
   `DescriptionEditorDraft.cs`、`BbCodeEditing.cs`、`UiPreferences.cs`、`InputScrollPolicy.cs`，
   这些文件只属于旧 mod 版，但测试还在覆盖它们。

3. **回滚**。`builds/` 里留着 1.0.0 / 1.1.0 / 1.1.1 等历史构建产物；这些大文件只在本机保留（`.gitignore` 已排除 `outdate/builds/`），不在 Git 仓库中。

## 不要做的事

- 不要在 `outdate/` 里继续加功能。要改行为，改 `src/`。
- 不要删 `outdate/src/*/Core/` 里的文件——测试工程直接引用它们，删了测试就编译不过。
- 不要改 `manifest.xml` 的版本号去发版，那个 mod 已经不能发布了。
