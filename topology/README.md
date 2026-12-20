# NetScope PLC 拓扑与本机急救版 v0.15.0

[下载 Windows x64 完整包](https://github.com/t-yang-only/NetScopePLC/releases/download/v0.15.0/NetScopePLC-Topology-v0.15.0-win-x64.zip) · [校验值](https://github.com/t-yang-only/NetScopePLC/releases/download/v0.15.0/SHA256SUMS.txt)

在 Windows x64 上解压并运行 `NetScopePLC-Topology.exe`。无需安装 .NET。查看拓扑、诊断和保存配置不要求管理员权限。完整包中的 `docs/topology.html` 可离线查看。台账仅在窗口内保留，关闭后请重新导入。此包不含扫描主程序。

## 输入与显示

- 「打开清单…」支持多选 UTF-8 CSV 和 TSV。载入成功会替换当前记录，读取失败则保留当前清单。可从「保存示例模板」开始。名称中包含逗号时请用双引号包裹。
- 区域、IP 必填。名称、类型、状态、记录时间、来源、网段、主机名、MAC、厂商、上联IP 可选。网段使用包含本行地址的完整 IPv4 CIDR。示例为 `192.0.2.0/24`。同一字段只保留一列。
- 每行最多填一个直接上联。程序在整个清单中按区域和 IP 匹配，重复地址、自连、环路和缺失引用会标记待核对。留空不猜测连线。清除筛选即可找回「上联已筛除」的设备。
- 台账类型和厂商优先。名称或主机名推断的类型会标注「推测」，MAC 可查询注册厂商。状态空白显示「未确认」。静态记录不能证明设备此刻在线。
- 填写了上联且不超过 400 条时，导入后直接显示拓扑。大型清单请先筛选。导出 PNG 保存当前筛选的完整图，图幅过大时需进一步按区域拆分。

## 本机网络急救

1. 网络正常时，打开「断网急救」，选择本机网卡并保存配置。每张网卡在当前用户的 `%LOCALAPPDATA%\NetScopePLC\TopologyRecovery` 下保留一份恢复点，再次保存会覆盖旧记录。DHCP 只记录地址模式，不会把租约转成静态地址。
2. 要执行修复或恢复，请使用同一账户以管理员身份启动。检查链路、地址、网关与 DNS。选中 DHCP 网卡时「一键修复」会续租该网卡并刷新本机 DNS 缓存；静态地址只刷新缓存。多地址、多网关请手动核对。
3. 如需还原设置，核对目标网卡、网关和 DNS 后点「恢复此配置」。确认后会写入设置，当前连接可能中断。如有步骤失败，请复查当前配置，原恢复点仍保留，可重新尝试。复查只验证本机设置，不代表外部网络已恢复。

## 更新提醒

点击「检查更新」可手动查询 [GitHub Releases](https://github.com/t-yang-only/NetScopePLC/releases)。勾选「GitHub 更新提醒」后，程序在启动时及每 6 小时检查一次正式版；取消勾选即可关闭。默认关闭，不上传台账或网卡信息，不自动下载安装。关闭程序后不再检查。

## 构建和验证

在 Windows 上安装 .NET 10 SDK，在仓库根目录执行以下 PowerShell 命令。

```powershell
dotnet run --project topology/checks/OfflineChecks.csproj -c Release
dotnet publish topology/NetScopePLC-Topology.csproj -c Release -p:DebugType=None -o topology/bin/package
$program = (Resolve-Path topology/bin/package/NetScopePLC-Topology.exe).Path
$test = Start-Process -FilePath $program -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($test.ExitCode -ne 0) { throw "自检失败 $($test.ExitCode)" }
```

离线检查以模拟命令测试修复和恢复逻辑。程序自检覆盖 8 条记录、6 条上联、离线库、PNG 导出、筛选和空结果、急救按钮初始状态及更新通知去重。`--check-local` 另行只读检查本机网卡选择与刷新，`--example` 直接预览示例。桌面程序与 Rattle 实验分别构建。
