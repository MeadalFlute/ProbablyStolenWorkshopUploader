# 用 SteamCMD 维护创意工坊条目

游戏 1.0.0.6 之后，Mod 不能再调用 `SteamUGC` 发布内容；但 Valve 官方的 SteamCMD 仍然可以在游戏外
上传。下面是《深空当铺》（AppID `4348910`）的完整流程。

> 这是作者侧工具链，不会修改游戏文件，也不绕过游戏内的安全检查。

## 1. 准备

- 安装 SteamCMD（Valve 官方，`steamcmd.exe` 可放在任意目录）；
- 用**拥有《深空当铺》并已同意 Steam 创意工坊协议**的账号登录；
- 准备内容目录：`manifest.xml`、DLL 和其他文件直接位于该目录根下，不要多套一层文件夹。

首次登录或换机时需要输入密码与 Steam Guard 验证码；只在 SteamCMD 控制台输入，不要写进脚本。

## 2. 写 workshop.vdf

```text
"workshopitem"
{
    "appid"           "4348910"
    "publishedfileid" "0"
    "contentfolder"   "D:\\build\\my-mod"
    "previewfile"     "D:\\build\\preview.png"
    "visibility"      "2"
    "title"           "我的 Mod"
    "description"     "[h1]我的 Mod[/h1]\n\n说明文字……"
    "changenote"      "本次更新内容……"
    "tags"
    {
        "0" "Mod"
        "1" "Gameplay"
    }
}
```

字段说明：

| 字段 | 说明 |
| --- | --- |
| `appid` | 固定 `4348910` |
| `publishedfileid` | 新建填 `0`；更新已有条目填该条目的数字 ID |
| `contentfolder` | 要上传的内容根目录（`manifest.xml` 所在目录） |
| `previewfile` | 封面 PNG/JPEG，可省略（更新时省略会保留远端封面） |
| `visibility` | `0` 公开、`1` 仅好友、`2` 私密、`3` 不公开列出 |
| `title` | 标题，少于 129 个 UTF-8 字节 |
| `description` | Steam BBCode，少于 8000 个 UTF-8 字节；换行用 `\n` |
| `changenote` | 更新说明，可省略 |
| `tags` | 必须属于该游戏工坊的标签列表（如 `Mod`、`Gameplay`、`Mono`、`Translation`、`tools`）；不确定时先留空 |

SteamCMD 只支持连同内容一起上传，没有“只改标题/描述、保留远端文件”的模式。

## 3. 上传

```powershell
steamcmd.exe +login <你的账号> +workshop_build_item "D:\build\workshop.vdf" +quit
```

- 密码与 Steam Guard 按提示输入；
- 新建条目时 `publishedfileid` 为 `0`，成功后会写入新 ID（同时可从日志中读取，见下）；
- 更新条目时先填好已有 ID，避免重复创建；
- 网络不稳时可能出现 `Timeout uploading manifest`，检查代理/VPN 后重试；
  SteamCMD 支持系统代理，也可以在启动前设置 `HTTP_PROXY` / `HTTPS_PROXY`。

## 4. 确认成功

SteamCMD 的日志在 `<steamcmd 目录>\logs\workshop_log.txt`，成功时类似：

```text
[AppID 4348910] Uploaded new content ( ManifestID ... ) for item 3830799497.
[AppID 4348910] Uploaded new workshop preview file D:\build\preview.png
[AppID 4348910] Upload finished for workshop item 3830799497 : OK
```

失败时会是 `Upload workshop item ... failed (原因)`。控制台里也会出现
`Success.` 或 `ERROR! ...`。

## 5. 收尾

- 成功创建/更新后，把 VDF 里的 `publishedfileid` 保留为真实 ID；
- SteamCMD 不能删除条目。测试条目请在 Steam 网页的“作者工具”里删除或隐藏；
- 建议把 VDF 和内容目录留在版本库外，避免把本地路径提交到仓库。

## 参考

- Valve：Steam Workshop 实现指南
  <https://partner.steamgames.com/doc/features/workshop/implementation>
- Valve：SteamCMD
  <https://developer.valvesoftware.com/wiki/SteamCMD>
