# XmlAttrReorder —— XML 属性顺序重排工具

按"模板 XML"里各标签的属性出现顺序，把"源 XML"里同名标签的属性重排成一致顺序。典型场景：61850 通信参数表（commpara）里 `ITEM` 标签属性五花八门（`id/value/desc`、`id/value/doName/desc`、`id/value/ld/ln/desc`、`chnl/id/prompt/val` 等），需要统一成固定顺序后入库/比对。

WinForms + .NET Framework 4.8，x86 单文件 exe，无任何第三方依赖。

## 核心设计：纯文本扫描

不经过 `XmlDocument` 序列化——那会改变引号、空白、换行、自闭合写法。工具直接在文本层扫描：

- 每个开始标签拆成"标签名 + N 个属性槽位 + 结尾（`>` 或 `/>`）"，每个槽位 = 前导空白 + 属性本体。
- 重排只交换属性本体的次序，**前导空白留在原槽位不动**——缩进、换行、连续空格、Tab 全部保持原样。
- 引号内的 `>`、CDATA、处理指令、DOCTYPE、结束标签均正确跳过，文本内容与注释外壳原样保留。

## 模板顺序的合并规则

同名标签在模板里以多种属性形态出现时（首次出现定义骨架），后续形态的新属性按以下规则合并为一个统一顺序：

1. `ld`、`ln`、`doName` 三个属性**固定插到首个 `desc` 之前**，同时存在时相互按 `ld → ln → doName` 排（无论它们在模板里出现的先后）。
2. 其它新属性按首次出现的先后**追加到尾部**。

以 commpara 模板为例，`ITEM` 合并后的统一顺序为：

```
id → value → path → ld → ln → doName → desc → chnl → prompt → val → stvalue
```

对照各形态的重排结果：

| 模板/源里的形态 | 重排后 |
|---|---|
| `id, value, desc`（普通点） | `id, value, desc`（不变） |
| `id, value, doName, desc`（61850 点） | `id, value, doName, desc` |
| `id, value, ld, ln, desc`（直挂设备） | `id, value, ld, ln, desc` |
| 三者同现且源里乱序 | `id, value, ld, ln, doName, desc` |
| `chnl, id, prompt, val`（103 类点） | `id, value, chnl, prompt, val`（相对顺序保持） |

## 注释里的标签

`<!-- -->` 按边界整条识别（XML 注释不允许嵌套，第一个 `-->` 即结束）：

- 解析模板时，注释里的标签**照样解析**、参与顺序合并；
- 重排源文件时，注释里的标签**照样按规则重排**（注释紧跟的标签按 `<!--` 拼名记录，如 `!--<ITEM`），注释外壳原样保留；
- 连续多条注释逐条处理，同一条注释里的多个标签全部生效。

## 使用

- 界面：选择模板文件、源文件、输出文件 → 载入模板后左侧列出标签、右侧列出该标签的属性顺序（选中后可用上下按钮手工调整）→ 执行重排。
- 命令行自检：`XmlAttrReorder.exe --selftest [输出文件]`，内置 14 条边界用例（单引号、多行属性、注释、CDATA、命名空间、多形态合并等）。

## 构建

```
build.bat                    # Release|x86，结束处等待按键（双击可见结果）
build.bat Debug              # Debug|x86
NOPAUSE=1 build.bat          # 脚本/工具链调用：不等按键直接退出
```

用 Visual Studio 2022 打开 `XmlAttrReorder.csproj` 直接生成亦可。产物：`bin\Release\XmlAttrReorder.exe`。

## 已知边界

- 模板未覆盖的标签原样保留（界面上有计数提示）；模板未列出的属性保持原相对顺序放到尾部。
- 属性名匹配先精确匹配，再尝试去掉命名空间前缀（模板写 `name`，源里是 `ns:name` 也能对上）。
- 形态未命中时回退到"属性交集最大"的形态顺序，交集之外的属性保持原相对顺序放尾部。
