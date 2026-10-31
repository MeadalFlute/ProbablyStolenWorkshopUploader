[中文](README.md) | [EN](README.en.md)

# 深空当铺创意工坊上传器

> **状态：已停止维护，2026-10-31 起不可用。**
>
> 游戏 1.0.0.6 的 Modding Security Update 把 Mod 调用创意工坊写入接口
> （`CreateItem` / `StartItemUpdate` / `SetItem*` / `SubmitItemUpdate`）标记为 `workshop-publish`
> 硬性限制：扫描器拒绝加载，运行时 `ModSteamGuard` 还会拦截。本 Mod 无法加载，也不能再发布或更新
> 任何工坊条目。

- 最后版本：0.5.3
- 作者：米德
- 许可：[AGPL-3.0](LICENSE)
- 来源：参考并改造自 BAKAOLC 的
  [STS2-WorkshopUploaderMod](https://github.com/BAKAOLC/STS2-WorkshopUploaderMod)（AGPL-3.0）。
  原项目面向《杀戮尖塔 2》，本项目针对《深空当铺》的 Unity / IMod 重新实现。

## 现在怎么维护工坊项目

游戏内已无法上传。作者侧请改用 Valve 官方的 **SteamCMD** 在游戏外维护条目，完整模板与步骤见
[docs/STEAMCMD.md](docs/STEAMCMD.md)。概要：

1. 准备内容目录：`manifest.xml`、DLL 等直接放在根目录；
2. 写 `workshop.vdf`：`appid 4348910`、`publishedfileid`（新建填 0）、`contentfolder`、
   `previewfile`、标题、描述、标签；
3. `steamcmd +login <账号> +workshop_build_item workshop.vdf +quit`，
   密码和 Steam Guard 在 SteamCMD 控制台输入。

请不要使用声称绕过游戏安全检查的改版。

## 仓库内容

- `src/ProbablyStolenWorkshopUploader/`：Mod 源码（netstandard2.1）
- `tests/`：离线测试
- `docs/`：历史说明、工坊文案、SteamCMD 指南
- `scripts/`：打包、部署、图标生成

构建（需要游戏的 `Managed` 目录）：

```powershell
dotnet build src\ProbablyStolenWorkshopUploader\ProbablyStolenWorkshopUploader.csproj -c Release
```

旧版使用说明与功能细节见 [docs/WORKSHOP-GUIDE.zh-CN.md](docs/WORKSHOP-GUIDE.zh-CN.md)。

## 第三方与许可

本项目源码采用 [AGPL-3.0](LICENSE)。CodeKicker.BBCode、Lucide/Feather 等第三方的许可见
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。游戏、Unity、Steamworks.NET 由玩家自己的游戏
安装提供，不随仓库或发布包分发。
