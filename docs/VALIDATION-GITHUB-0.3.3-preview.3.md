# PC Watt 0.3.3-preview.3 发布验证

2026-11-29（北京时间）。发行标签 `v0.3.3-preview.3`、应用内产品版本记录和打包所用源码对应提交 `fd5994b584bd0083c405e8c1c238ac3f63607cda`。[GitHub 发布页](https://github.com/yan450863-ui/PCWatt/releases/tag/v0.3.3-preview.3)

## 包体检查

- 349 项 Release 测试全部通过。本机报告位于 `artifacts/test-results/0.3.3-preview.3/release-0.3.3-preview.3.trx`。
- 在隔离目录完成安装和卸载，验证包内 .NET 10.0.12 运行时和 SQLite 可用。测试前后的本机设置文件与自启动项一致。
- ZIP 的 522 个文件逐一通过 SHA256 比对，内容与构建目录一致。包内 `appsettings.json` 与项目默认配置一致，用户数据库、备份和日志均留在本机。
- GitHub 核对了全部附件的字节数与 SHA256。安装程序尚无 Authenticode 签名。

## 发行附件

| 文件 | 字节数 | SHA256 |
| --- | ---: | --- |
| PCWatt-0.3.3-preview.3-Setup-win-x64.exe | 57280764 | `4217586c49a9ddc8910495e2822ba810548db8ab149cc7c09849b3f9e158f253` |
| PCWatt-0.3.3-preview.3-win-x64.zip | 80798871 | `ee3547845061e681632e147a62f8b7d8dfec7263e65726c77c619c06f8654bd7` |
| SHA256SUMS.txt | 210 | `3a54f82732ea3f4a8f82fcdd1b8c34a195633587e83c6293c1a99cccc0ea48cc` |
| PCWatt-0.3.3-preview.3-Readme-zh-CN.txt | 5411 | `5ae124c737dec22854b85e869317a48b6f3c6e20e44876000cc17ed16071f71c` |
