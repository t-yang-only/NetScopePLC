# NetScope PLC 离线拓扑的 Rattle 实验

这里的 0.14.0 指本地开发时的台账原型。实验目录保留了当时的 C# 基准，复测不依赖未发布的桌面程序。Windows 发布版本保持不变。

[在浏览器中打开离线报告](../../docs/rattle-benchmark.html)可切换 Windows 中位数、P95 和三幅示例拓扑。完整计时记录保存在 [Linux 结果](results/linux.json)和 [Windows 结果](results/windows.json)中。时间单位为毫秒，原始样本的单位为纳秒。

## 测量结果

在 Windows 上，已编码的树形台账通过标准输入传入 WSL，读回布局。下表为中位数。

| 总记录数 | 原版进程内计算 | 新启 Rattle 进程 | 复用 Rattle 进程 | 复用时的结果 |
|---:|---:|---:|---:|---|
| 400 | 0.229 ms | 171.302 ms | 0.475 ms | 原版快 2.07 倍 |
| 10,000 | 5.656 ms | 182.987 ms | 1.843 ms | 实验版快 3.07 倍 |
| 100,000 | 120.324 ms | 163.645 ms | 19.482 ms | 实验版快 6.18 倍 |

**建议保留现有 Windows 版。** 为一次导入单独启动 WSL 进程，三档用例都更慢。在持续批量处理大台账时，复用工作进程有收益。原版筛选时会复用已有索引，单纯切换筛选时不能套用全量重建的倍数。

## 边界与实现

- 仅重写 [InventoryTopology.cs](baseline/InventoryTopology.cs) 的计算逻辑。Rattle 接收已经标准化的台账字段，输出上联、诊断标记、区域边界、卡片坐标与画布尺寸。CSV 解析、设备分类、WPF 绘制、PNG 导出、网卡操作及版本提醒不在实验范围内。实验没有做网络探测。
- [index.rt](src/index.rt) 按区域和地址建表，使用行号记录上联与地址歧义，使用迭代路径查找环路。[layout.rt](src/layout.rt) 在全表校验后处理可见子集，使用栈排列分支，并按区域和网段排列独立节点。可见上限与原版相同，均为 400 条。输入顺序决定设备显示顺序。
- [main.rt](src/main.rt) 使用 Rattle 的 [Rust 方言](https://github.com/anthropics/rattle/blob/main/rattle/tests/dialect/README.md)。程序通过 Rattle 编译器构建。实验采用 `-O3 --unproved`，没有做形式化证明。请仅在隔离环境处理可信的测试输入。上游将其标为[研究预览](https://github.com/anthropics/rattle)，[目前只支持 x86-64 Linux](https://github.com/anthropics/rattle/blob/main/rattle/README.md)。
- 原始测量直接编译本地原型的项目源文件。[独立复测项目](baseline/TopologyBaseline.csproj)固定了同一份拓扑实现、数据模型与 IPv4 校验方法。两边使用不同的字符串表示、哈希表、IPv4 校验方式和对象分配策略，测量结果包含这些差异。不能从实验推算其他模块的性能。

## 如何复测

在具备 .NET 10 SDK、Python 3.10 以上和 AVX2 的 Linux x86-64 环境中，从本项目根目录执行。先按[上游构建说明](https://github.com/anthropics/rattle/blob/main/rattle/README.md#building-from-source)准备可信工具链。下方的 RATTLE_ROOT 指向上游仓库内含有 `build/rattle` 和 `library` 的子目录。

```bash
dotnet build experiments/rattle/baseline/TopologyBaseline.csproj -c Release
dotnet run --project experiments/rattle/baseline/TopologyBaseline.csproj -c Release --no-build
export RATTLE_ROOT=/path/to/anthropics/rattle/rattle
mkdir -p tests/bin/rattle-lab
bash experiments/rattle/build.sh "$RATTLE_ROOT" "$PWD/tests/bin/rattle-lab/topology"
python3 -B experiments/rattle/compare.py ./tests/bin/rattle-lab/topology --results tests/bin/linux-repeat.json
```

可将可执行文件参数换成具有相同标准输入输出的沙箱启动脚本。Windows 调用开销需从 Windows 上的项目根目录另测，目标为 WSL 里的绝对路径。脚本默认使用 Ubuntu，可用 `--distro` 指定其他发行版。

```powershell
dotnet build experiments/rattle/baseline/TopologyBaseline.csproj -c Release
python -B experiments/rattle/bridge.py /absolute/path/to/isolated-launcher --results experiments/rattle/baseline/bin/windows-repeat.json
```

- [compare.py](compare.py) 固定随机种子为 140，先逐行比较 32 组差异用例，再比较 6 种规模与形状。每种样本启动 4 对进程，交替先后次序。每次前 7 轮预热，之后测 31 轮，合计每个引擎每种样本 124 次。计时从建索引前到布局结束，排除输入解析、结果序列化、进程启动与最终对象释放。两边输出不一致立即终止。
- [bridge.py](bridge.py) 单独测 Windows。原版只计进程内计算，预热 7 次后计 31 次。WSL 每种方式预热 1 次后计 11 次，包含已编码数据的传输、程序内部解析、计算、返回和读取结果。单次启动还包括 wsl.exe、沙箱启动和退出，复用模式排除启动。每档复用结束再发送空台账检查残留。输入编码、CSV 读取、WPF 渲染均未计入。
- 树形样本每区 1,000 行，区域之间重复使用地址，每个父节点最多 8 个子节点。长链样本只有一个区域。大样本对所有行建索引，前 400 行可见。P95 按最近秩计算，11 次样本的 P95 即最大值。
- Windows 和 Linux 测试入口都强制 UTF-8，避免中文分区标签受系统代码页影响。计时进程关闭 .NET 分层编译。首次加载、后台任务和垃圾回收会影响尾延迟。

## 实验环境与版本

测量使用 AMD Ryzen 9 9850HX、Ubuntu 24.04.3 / WSL2、Linux .NET 10.0.16、Windows .NET 10.0.2。WSL 分配约 1.9 GiB 内存。标准库来自 [Anthropic 的 3237c149](https://github.com/anthropics/rattle/tree/3237c1496bb7566637d2bacf51c67d8c984d4e56)。编译器取自[社区预构建包 v0.1](https://github.com/ngomes82/rattle-toolchain/releases/tag/v0.1)，校验了下载包摘要，未独立从源码重建编译器。编译器及其生成的程序均在断网的 Bubblewrap 沙箱中运行，未加入 Windows 发布包。

以下摘要记录当时使用的文件。Rattle 会将源码路径写入可执行文件，在其他目录构建得到的程序摘要可能不同。复测时请核对输出和测试状态。仓库不分发编译器或实验二进制文件。

| 文件 | SHA-256 |
|---|---|
| 社区工具链归档 | `c0df7a284262891ae362b4295c0a3fe5b0d7505fb337fbf1f5dd808ff9e50b4a` |
| Rattle 编译器 | `f33002fbf311d44a0c1d4df229dbcbed5bdb06e401a992fb12f615fdc35747e0` |
| 本次测量的 Linux 程序 | `7b8f80b01fe81826394dc57d589a212e0325e05894dfad945f99b7aa6a8efeaa` |

## 输入输出

单次输入为 UTF-8。首行为重复次数（1 至 1000），后续每行按制表符分隔，依次为区域、IPv4、上联 IP、网段、可见标志（1 或 0）。字段不能含换行或制表符。上联可留空，网段仅作为分组标签。常驻模式首行用 `stream`，之后每次先写十进制字节数与换行，再写完整的单次输入，单次最多 16 MiB。关闭输入即退出。

输出中 D 表示画布尺寸，G 表示本组首行编号、顶部、组高和数量，N 表示原始行编号、上联、横纵坐标和提示。行号从 0 起，上联使用原始行号加 1，0 代表没有可见上联。末尾每轮一行 T，两个数分别为建索引和完成布局时的累计纳秒数。
