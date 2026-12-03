# 验证说明

[English](validation.md) | 中文

## 选择检查

- **文档变更：**运行 `python scripts/check-docs.py`。
- **C# 代码格式：**运行 `python scripts/format.py --check`。
- **局部代码变更：**运行对应的单元/集成测试套件（见[快速循环](development.zh.md#快速循环)）。
- **运行时、打包、兼容性或发布变更：**运行 `python scripts/verify.py`（作者与包消费路径同时运行 `python scripts/verify-authoring.py`）。

保持必需 CI 检查通过；本地补充运行不能将失败的完整门禁转为通过，不同候选版本也不能拼凑为一次验收结果。

## 当前发行与源码

- **最新已公开发布版本（`0.2.2-alpha.1`）：**[发行页](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1)提供已发布的 `net10.0` 预览版的标签、正式发布工作流、制品清单和摘要。
- **当前源码／`0.2.2-alpha.2` 发行候选（待正式标签发布）：**已在 `main`（`0c36dca`）冻结，运行于 `.NET 11`（`SDK 11.0.100`、单一 `net11.0`、C# 14），沿用同一[上游锁](../upstream.lock.json)（DSH `0.2.2-rc.5` / `9c2670d`，Cordis `4.1.0`）。`.NET 11` 迁移（[PR #43](https://github.com/gentt1024/Cordis.NET/pull/43)）与本地 `Complete` 监听及 `Failed` Fiber 对齐（[PR #44](https://github.com/gentt1024/Cordis.NET/pull/44)）均已通过 Windows/Linux CI 及实体 Mac 同批消费，且独立下游消费者已在长驻 Host 中验证了普通 `dotnet build` 自动接管、`Failed` Fiber 单次 Apply 保留与健康 `Complete` 恢复。`0.2.2-alpha.2` 的正式公开发布仍须取得 `v0.2.2-alpha.2` 标签发行运行的通过结果及对应新标签的实体 Mac 回执，并在核对后批准 `nuget-production`；候选运行不能替代正式标签发行证据。

Core 与升级差分轨迹直接与 `9c2670d3bce5275e0d1610272958121af87787bb` 的输出对照；Windows 原始源码测试记录独立的验证补丁身份。真实浏览器消费者通过运行中的 Profile Loader 切换客户端模块来源，验证发布、无改动重建与撤回最后一个来源后的 HTTP 响应。

在 PR 与发布工作流中，portable 消费任务在 Linux 运行时验证成功并上传已验证批次后启动，核对生产端回执与当前检出、运行轮次、尝试次数以及包/运行时/作者工具摘要。Windows 运行时验证独立运行。PR 必需检查与发布封包任务都等待两侧运行时、上游源码检查与全部已调度 portable 消费任务通过。

在常规 Linux CI 运行中，portable 任务在下载的 Linux 批次上执行 CLR 部署、多入口、Typert 与 Remote 包消费（含 Typert Native AOT 调用方）。生产端在记录批次摘要前仍检查包内容、符号、独立 HTTP 消费者及 JIT/AOT。Windows 同时验证自产包与下载的 Linux 批次。本地包验证与打标签发布运行完整生产端套件。

新增包检查默认留在生产端。仅在确认 `scripts/verify-portable-authoring.py` 会在下载的 Linux 批次上以等价输入、RID 与 AOT 选项运行同一脚本后，才将其迁入 `scripts/verify.py` 的 `consume_portable_packages`。

## 实体 macOS 验收

对于平台或作者工具候选，维护者在实体 Mac 消费通过验证的 Linux 批次后签收。正式发行须在批准 `nuget-production` 前取得**正式 tag 及其发行运行**对应的新回执。Mac 回执缺失或失败时暂停该审批。Windows 和 Linux 继续在 GitHub Actions 验证；实体 Mac 的结果与托管作业结论分别记录。

1. 在大小写敏感的 APFS 卷检出生产端实际使用的提交。使用 `global.json` 选定的 SDK、`portable-authoring.yml` 指定的 Node 和 Python，以及真实 Chrome。检出目录、验证输出和临时文件均放在该卷上。
2. 从同一次 Linux 运行及尝试下载原始包批次与 `portable-authoring-inputs`，逐个核对 GitHub 提供的 ZIP SHA-256 后解压。将 `GITHUB_RUN_ID` 和 `GITHUB_RUN_ATTEMPT` 设为生产端的值，供脚本核对其回执。在检出目录运行：

   ```sh
   npm ci --prefix clients/modules --ignore-scripts
   python3 scripts/verify-portable-authoring.py --packages "$packages" --inputs "$inputs" --output "$new_output"
   ```

   两个输入路径指向解压目录，输出目录须尚未创建。Mac 运行 JIT 和无头 Chrome。Native AOT 和 Windows/Linux 的 CLR 部署由各自的检查覆盖。
3. 确认 `results.json` 为 `requested-checks-passed`，且所有请求步骤均以零退出。记录实际提交和树、运行与尝试、生产作业、包版本、两份制品的 ID 和 ZIP 摘要、工具摘要、环境、步骤及浏览器结果，以及原始结果和证据索引摘要。原件保存在维护者可访问、保存期限超过 Actions 的位置。候选评审链接脱敏回执，正式版将该 tag 自己的回执随发行证据公开。[PR #43 回执](../verification/net11-authoring-2026-12-03/macos-portable.json)提供了实例。

## 当前 U1 验证范围

当前行为基线为 DSH `0.2.2-rc.5`（`9c2670d3bce5275e0d1610272958121af87787bb`）。上游原始测试运行在已记录的派生树 `f4f0f3f8bb6dfb5aebf7767f4a1550a0401d8fc6` 上（见 [candidate-adaptation.json](../reference/candidate-adaptation.json)）；Core/Loader 原始用例来自 `0b96d9fd517b998e44e2209560c9e5f0671ce933`。[执行清单](../reference/candidate-manifest.json)与[文件计数](../reference/candidate-suite-counts.json)标明选定的源码套件范围。原始源码执行与原生差分结果使用独立回执。

通过上游源码用例只证明源码执行，通过原生消费者只证明该消费者的合同，两者单独都不能证明逐条断言一一等价；`已实现`、`已执行` 与 `已审查断言` 保留各自的[兼容性状态词汇](compatibility.zh.md#状态词汇)。不可变的[历史清单](upstream-tests.json)与[候选增量审查](candidate-delta-review.json)单独保留。

配置差分轨迹直接与 `0.2.2-rc.5` 对照（包括 C15 的 Pending/直接/Loader volatile 更新、C23 插入子树所有权与 C25 随激活退出的更新钩子）。Core 生命周期与配置访问验收用例位于 [Core 行为测试](../tests/Cordis.Core.Tests/UpstreamTests.cs)与 [scenario-map.json](scenario-map.json)。历史 `0.2.1-rc.2` 的 `C01–C22` 覆盖索引与 S10 晋升边界见 [0.2.1-rc.2-candidate-coverage.zh.md](archive/0.2.1-rc.2-candidate-coverage.zh.md)。

## 已发行版本证据

- **[0.2.2-alpha.1](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.2-alpha.1)：**已公开发布的 `net10.0` 预览版（SDK `10.0.114`），在标签提交 `0239a4750ce128cca1df3629cbaf398417e7d6c5` 采纳 DSH `0.2.2-rc.5` / Cordis `4.1.0`，验证覆盖 Windows x64 与 Linux x64（含 `.NET 10` 与 `.NET 11` portable CLR 消费）。
- **[0.2.1-alpha.4](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.4)：**该版验证要求 Windows 与 Linux 消费同一批 Linux 生产的包、浏览器运行时与作者工具；该版本暂缓 macOS 作者工具与浏览器验证。
- **[0.2.1-alpha.2](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.2)：**在标签提交 `4da57d783d77f31ee94839fce099183a06ad3367` 通过[正式运行 41412379531](https://github.com/gentt1024/Cordis.NET/actions/runs/41412379531) 的全部 18 个任务。
- **[0.2.1-alpha.1](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.1-alpha.1)：**2026-10-27 发布；在标签提交 `a2728c7e929a01a586fc714d9b397eaf9549e153`（固定 DSH `687f282e8625c6b8d11ff58211a90524be2e4317`）通过[正式运行 40428314986](https://github.com/gentt1024/Cordis.NET/actions/runs/40428314986) 的全部 18 个任务。
- **[0.2.0-alpha.5.2](https://github.com/gentt1024/Cordis.NET/releases/tag/v0.2.0-alpha.5.2)：**通过其[七任务正式运行](https://github.com/gentt1024/Cordis.NET/actions/runs/39145687915)。

早期版本证据仅附着于对应标签，不验证之后的源码修改。

## 已接受风险与证据边界

- **Jint 冷启动延迟：**Jint 引擎冷构造与原生初始化可能延迟 HMR 刷新、排队工作与排空关停。历史超时仍记录为失败，CI 通过不建立产品延迟上限。HMR 协调回归为每次刷新（含首次使用 Jint）留出最高 30 秒预算，同时仍要求错误发布、状态保留、恢复与清理。
- **平台与 IDE 范围：**
  - **当前 `.NET 11`（`0.2.2-alpha.2`）验收：**Windows x64 与 Linux x64 在 GitHub Actions 运行（运行时、上游源码分片、包与 AOT，以及同批 portable CLR 消费）；macOS 采用大小写敏感 APFS 卷上的实体 Mac 验收，以 JIT 与无头 Chrome 消费同一 Linux 批次（不代表完整运行时、应用或 Native AOT 验收），正式发布前须取得对应正式 tag 的新回执再批准 `nuget-production`。
  - **原 U1（`0.2.2-rc.5` / `0.2.2-alpha.1`）集成验收：**覆盖 Windows x64 与 Linux x64（运行时、上游源码分片、包与 AOT，以及 `.NET 10` / `.NET 11` portable CLR 消费）；该轮 U1 验收不包含 macOS。
  - **历史 macOS 证据：**早期已发布版本（`0.2.0-alpha.5.2`、`0.2.1-alpha.1`、`0.2.1-alpha.2`）仅包含同批次 macOS 作者工具与浏览器消费检查（不含完整运行时、应用或 AOT 验收）；`0.2.1-alpha.4` 暂缓了 macOS 验证。
  - **IDE 与 UI 边界：**Rider 验收不覆盖其他 IDE。Windows 打开文档只证明系统移交，不覆盖编辑器内容或其他桌面平台。WPF、Avalonia、Godot .NET 与 Blazor 仍属于需要独立集成证据的消费者（见[剩余支持边界](development.zh.md#剩余支持边界)）。
- **作者目录保护：**防止输出意外覆盖输入，不构成对抗恶意并发文件修改的沙箱。

## 历史证据

- [.NET 11 迁移与本地链接作者显式刷新实验](archive/net11-linked-authoring.md)

- **晋升前 S1–S10 验证日志（2026-10）：**[archive/2026-10-validation-log.zh.md](archive/2026-10-validation-log.zh.md)
- **历史 `0.2.1-rc.2` 能力覆盖（`C01–C22`）：**[archive/0.2.1-rc.2-candidate-coverage.zh.md](archive/0.2.1-rc.2-candidate-coverage.zh.md)
- **早期 pre-alpha5 验证记录：**[1ed99e39/docs/validation.md](https://github.com/gentt1024/Cordis.NET/blob/1ed99e39c44c8f7ecbd064b365b8ebb31530f3c4/docs/validation.md)
- **已跟踪的机读回执：**[verification](../verification)（Git 不保存未跟踪的包、TRX 文件、截图或已过期 CI 制品）。
