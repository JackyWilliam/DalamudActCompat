# 2026.11.25 网络兼容修复（国际服 7.58 热修 / 国服 7.59）

国际服、国服、韩服在 2026-12-01 同一天更新到 `2026.11.25.0000.0000`（国际服、韩服称 7.58 热修，国服称
7.59）。1.0.1.3 启动解析器时抛 `No supported zone receive signature for game 2026.11.25.0000.0000`：
接收签名版本门不认这个版本号，落回 7.57 以前的旧签名，而该旧签名在新客户端中不存在（国际服用户日志里
`IndexOf returned FFFFFFFF`）。因此战斗统计、日志与依赖解析器的扩展全部无数据。国服卫月在写下本记录时
仍只支持 `2026.11.03`，国服用户要等卫月更新后才会遇到同一问题。

## 来源和改动

| 环节 | 本次版本 | 固定依据 |
| --- | --- | --- |
| IINACT | 2.10.4.0，保留 DACT 修改 | [官方版本差异](https://github.com/marzent/IINACT/compare/v2.10.3.12...v2.10.4.0)：取 OverlayPlugin 操作码、`ApplicableVersion`、版本号；`MultiSigScanner` 句柄释放与 `EndCombat` 空战斗保护本仓库已有等价实现；`FetchDependencies` 改从 GitHub 取国服解析插件属于运行时下载，DACT 随包分发解析器，不适用 |
| 接收签名 | 2026.11.25 沿用 7.57 两个精确编译变体 | 上游 2.10.4.0 的 `GenericDownSignature` 未变并把 `ApplicableVersion` 改为 2026.11.25；国际服用户日志确认旧签名 0 处命中。本机两个客户端都还停在 2026.11.03，这次没有做离线扫描 |
| Unscrambler.XIV | 7.58.0 → 7.58.1 | [perchbirdd/unscrambler cf00f70](https://github.com/perchbirdd/unscrambler/commit/cf00f70)（`Constants758h1`）；密钥表 `0x2323F80`、215 × 4 = 860 字节，与国际服用户运行时日志的 `opcodeKeyTableOffset 2323F80, opcodeKeyTableSize 35C` 一致 |
| OverlayPlugin Core | 0.19.113，国服/国际服/韩服 2026.11.25 同一张 12 项表；繁中区块保持 DACT 自己的 | IINACT 2.10.4.0 所带表与 [OverlayPlugin 0.19.114](https://github.com/OverlayPlugin/OverlayPlugin/releases/tag/v0.19.114) 的 `opcodes.jsonc` 内容相同 |
| Machina | 保留 DACT 分支，三地区 26 项表统一为 2026.11.25 | Global 取自 [marzent/machina fb6b78f](https://github.com/marzent/machina/commit/fb6b78fdb8203f26de27a0b769d35eb669778b12)；国服实际客户端导出 [Yarukon/FFXIVNetworkOpcodes 4a63f09](https://github.com/Yarukon/FFXIVNetworkOpcodes/commit/4a63f09) `CN_2026.11.25/machina.txt` 的 26 项与之完全相同；其中 12 项另与 Unscrambler 7.58.1 一致，ActorMove / ActorSetPos 与 OverlayPlugin（962 / 939）一致。韩服没有独立的客户端导出，依据是 OverlayPlugin 与 FFXIVOpcodes 都给韩服和国际服相同的值 |
| 抹茶 | 保持 DACT 兼容构建，Host 两地区统一重写为 2026.11.25 的 24 项 | 见下节 |
| 银山雀儿 | Host 归一化：InitZone `00CA`、FateInfo `031D`、ActorControlSelf `034E`，数据版本戳 `20261125` | 与抹茶表同源；InitZone 与 Unscrambler 7.58.1、ActorControlSelf 与 Machina 一致 |
| FFXIV ACT Plugin | 3.0.3.5 → 3.0.3.7，Logfile 身份重写为 IINACT 2.10.4.0 | [官方 3.0.3.7](https://github.com/ravahn/FFXIV_ACT_Plugin/releases/tag/3.0.3.7)（7.58 热修），经 `tools/sync-parser-dependencies.ps1` 同步 |

## 解混淆

国际服直接使用 Unscrambler 7.58.1 的官方配置，不再出现「ACT 网络兼容性警告」。国服同一构建但可执行文件
地址不同，继续走运行时扫描密钥表的路径：版本门加入 2026.11.25，要求扫描到的表长等于官方配置的 860 字节、
19 项混淆操作码齐全。国服这 19 项取国际服官方配置的值，其中 15 项用国服客户端导出逐项核对过（7.58 官方值
在 `CN_2026.11.03` 中对应的包，到 `CN_2026.11.25` 的数值与 Unscrambler 7.58.1 相同：Machina 覆盖的 12 项，
加上 Examine `0x8A`、UpdateGearset `0x36B`、UpdateParty `0x1EF`）。UnknownEffect01 / 16、ActionEffect02 / 04
四项不在国服导出里，这次没有国服一侧的独立来源，依据只有「同一构建、其余可核对的项全部相同」（7.58 时这四项
核对结果也是两区相同）；它们不在 Machina 的解析范围内，不影响战斗统计。国服 7.59 的密钥表地址和表长没有
实测；表长不符时会退回带警告的兜底路径，解析仍可用。

## 抹茶表的取值方法

这次不能像 7.58 那样直接用 FFXIVOpcodes：它的 7.58h 服务器包列表（PR #302）名称与数值对不上。以国服
客户端导出为真值，两边 7.58 数值相同、可以对上的 112 个包里只有 6 个在 7.58h 取值正确（客户端方向的
12 个包全部正确）。

取值改为「以 7.58 已验证的数值为锚点」：在国服 `CN_2026.11.03` 导出里找到持有该数值的包，再读它在
`CN_2026.11.25` 导出里的新数值。24 项由此得到，并与独立来源相互印证：

- Machina：ActorControl `0175`、ActorControlSelf `034E`、NpcSpawn `012C`、PlayerSpawn `00D1`、
  SystemLogMessage `02E2`、StatusEffectList `0393`；
- OverlayPlugin：CEDirector `0304`（772）；
- Unscrambler 7.58.1：InitZone `00CA`、Examine `008A`；
- FFXIVOpcodes 客户端列表：MarketBoardRequestItemListingInfo `00ED`、ClientTrigger `0125`。

FateInfo `031D` 与 WorldVisitQueue `00CD` 这次有值（国服导出里 7.58 的 `0374` / `0356` 与 DACT 当时核对
的数值相同），抹茶的 FATE 提醒、跨服排队提示和银山雀儿的 FATE 功能保持可用。

## 没有可信值、暂不解析的包

FishCaught、InventoryTransaction、ItemInfo、ResumeEventScene32（仙人微彩）只出现在 FFXIVOpcodes 的服务器
列表里，国服导出不含这四个包，抹茶上游（最后更新 11 月 12 日）与 zhyupe/ffxiv-opcode-worker（11 月 10 日）
也还没有新值。沿用 7.58 的编号会把无关的包送进这些解析器（例如 ItemInfo 的旧编号 `03DA` 现在是
MarketBoardItemListingHistory），因此两地区都不映射：

- 钓鱼仍有抛竿、咬钩、提竿、结束、收杆与切图重置，但没有「钓到的鱼」这一步；
- 抹茶依赖物品变动包和仙人微彩包的事件暂时没有。

可信来源发布后补回（参照 7.58 时 1.0.0.7 补回 FateInfo / WorldVisitQueue 的做法）。

## 验证与边界

- Scanner：2026.11.25 接受两个 7.57 变体、拒绝旧签名，不足三处匹配失败。
- Package：新增 `Patch758HotfixSmokeTests`（Unscrambler 7.58.1 官方配置的 19 项与地址、国服运行时路径及
  错误表长拒绝、三地区 Machina 与之对齐、215 项密钥表合成解码 ActorCast / ActionEffect）；Machina 三地区
  26 项、OverlayPlugin 三地区 12 项、IINACT / OverlayPlugin / Unscrambler / FFXIV_ACT_Plugin 版本与 FFLogs
  头部 `This is IINACT 2.10.4.0 (API 1.6.0) based on FFXIV_ACT_Plugin 3.0.3.7` 逐项断言。7.58 的
  Unscrambler 配置仍随包并单独测试，但不再与 Machina 当前表比对。
- Host：真实抹茶 DLL 两地区重写为 2026.11.25 表；钓鱼生命周期改为验证「没有 FishCaught 时旧编号不被当成
  钓到鱼、回到待机时正常结束」；7.57 / 7.58 的 FateInfo、WorldVisitQueue 旧编号和三个没有新值的 7.58 编号
  不再被识别；银山雀儿归一化为 2026.11.25。
- 以上为离线验证。实际 2026.11.25 客户端中的初始化、战斗统计、日志上传与扩展事件需在游戏内确认；国服
  要等卫月支持新版本后才能实测。
