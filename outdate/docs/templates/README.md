# 通用 Mod 说明与更新说明预设

这些文件从内置模板定义导出，与游戏内模板选择器中的预设相同。

- `builtin-publishing-zh.bbcode`：通用 Mod 说明，简中。
- `builtin-publishing-en.bbcode`：通用 Mod 说明，英文。
- 对应的 `.title.txt`：标题模板。
- `builtin-changes-zh.bbcode`：通用更新说明，简中。
- `builtin-changes-en.bbcode`：通用更新说明，英文。

变量：`{ModName}`、`{Version}`、`{Author}`、`{ModId}`、`{Date}`。
在游戏中套用会自动替换变量；独立编辑这些导出文件不会改变 DLL 内的预设。
自定义模板请在上传器设置中的模板管理页编辑并保存。

内置标题模板现为空，不替换已填标题；说明正文也不重复名称、版本、作者和安装步骤。
说明模板以玩家能获得的变化和实际体验为主，更新模板不重复名称或日期。
发布前请将占位文字改为自己的内容，删除无关章节，分别维护简体中文与 English 文案。
标题也需要作者手动填写对应语言。

游戏内模板保存正文语言：简体中文对应 `schinese`，English 对应 `english`。
套用发布说明会设置对应的标题／描述语言；套用更新说明不会改动该字段。
需要双语更新说明时，请把两种语言的内容合并在同一条正文中。
模板窗口内的作者提醒不会上传，导出文件只包含预设正文与可选标题。
旧的自定义模板没有语言标记时按“不指定语言”读取，不会自动覆盖其文本。

开发时重新导出：

```powershell
dotnet run --project tests\UploaderTests\UploaderTests.csproj -c Release -- --export-templates docs\templates
```
