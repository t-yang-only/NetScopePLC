# NetScope PLC 拓扑台账版 v0.14.0

[下载 Windows x64 完整包](https://github.com/t-yang-only/NetScopePLC/releases/download/topology-v0.14.0/NetScopePLC-Topology-v0.14.0-win-x64.zip) · [校验值](https://github.com/t-yang-only/NetScopePLC/releases/download/topology-v0.14.0/SHA256SUMS.txt)

在 Windows x64 上解压并运行 `NetScopePLC-Topology.exe`。不需要管理员权限或额外运行时。完整包中的 `docs/topology.html` 可离线查看。台账仅在窗口内保留，关闭后请重新导入。

## 输入与显示

- 「打开清单…」支持多选 UTF-8 CSV 和 TSV。载入成功会替换当前记录，读取失败则保留当前清单。可从「保存示例模板」开始。名称中包含逗号时请用双引号包裹。
- 区域、IP 必填。名称、类型、状态、记录时间、来源、网段、主机名、MAC、厂商、上联IP 可选。网段使用包含本行地址的完整 IPv4 CIDR。示例为 `192.0.2.0/24`。同一字段只保留一列。
- 每行最多填一个直接上联。程序在整个清单中按区域和 IP 匹配，重复地址、自连、环路和缺失引用会标记待核对。留空不猜测连线。清除筛选即可找回「上联已筛除」的设备。
- 台账类型和厂商优先。名称或主机名推断的类型会标注「推测」，MAC 可查询注册厂商。状态空白显示「未确认」。静态记录不能证明设备此刻在线。
- 填写了上联且不超过 400 条时，导入后直接显示拓扑。大型清单请先筛选。导出 PNG 保存当前筛选的完整图，图幅过大时需进一步按区域拆分。
- 程序没有后台网络服务。版本更新通过 [GitHub Releases](https://github.com/t-yang-only/NetScopePLC/releases) 发布，可在仓库中订阅 Releases。

## 构建和验证

在 Windows 上安装 .NET 10 SDK，在仓库根目录执行以下 PowerShell 命令。

```powershell
dotnet publish topology/NetScopePLC-Topology.csproj -c Release -p:DebugType=None -o topology/bin/package
$program = (Resolve-Path topology/bin/package/NetScopePLC-Topology.exe).Path
$test = Start-Process -FilePath $program -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($test.ExitCode -ne 0) { throw "自检失败 $($test.ExitCode)" }
```

自检在本地载入示例、检查 8 条记录和 6 条上联、测试离线厂商与类型库、绘制并导出临时 PNG，最后验证筛选和空结果。传入 `--example` 可以直接预览示例。桌面程序与 Rattle 实验分别构建。
