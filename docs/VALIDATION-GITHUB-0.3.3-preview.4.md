# PC Watt 0.3.3-preview.4 发布验证

2026-11-29（北京时间）。公开预览版已发布。

源码提交 `1492eabee4a808ae2a42c444738ba3c856df6753` 与发布标签、包内产品版本一致。

- 361 项 Release 测试全部通过。
- 隔离安装、包内 .NET 10.0.12 与 SQLite 检查、卸载通过，现有设置与自启动项核对一致。
- ZIP 共 522 个文件逐一与发布目录校验。用户记录、备份及日志保留在本机。
- 四个附件的远端大小和 SHA256 与本地一致。
- 安装包尚无 Authenticode 签名，多 DPI 和托盘溢出区悬停尚未逐一实机验证。

| 文件 | 字节数 | SHA256 |
| --- | ---: | --- |
| PCWatt-0.3.3-preview.4-Readme-zh-CN.txt | 5564 | `526d50cab22b658750cc33a315533f2fcf8c4119ad25fb34d4f92901d5c20429` |
| PCWatt-0.3.3-preview.4-Setup-win-x64.exe | 57283000 | `0476081f38f86db3101ae57ddc68f39ea32299cf4d31cabdd307e0733d79f5a9` |
| PCWatt-0.3.3-preview.4-win-x64.zip | 80804803 | `58e1326587e12caccf2e118853ca6f367af46c77d5cd954b38e66f1736d2c627` |
| SHA256SUMS.txt | 210 | `133d517f544b01f699cdd13581f8ad075625b766ec92c9851040378ad4b64dad` |
