# 上游基线与来源

[English](upstream.md) | 中文

锁定的上游提交与本地装配的验证提交是不同身份。`harness.sourceAdaptation` 选择[已审补丁记录](../reference/candidate-adaptation.json)，绑定上游树、唯一改动的实现文件、补丁摘要及可重建的派生提交。上游原始测试未改。文件名沿用 S10 发现阶段的名称，正式锁现选择该记录。native 适配见[兼容性](compatibility.zh.md)，限定范围见[能力覆盖](candidate-coverage.zh.md)。

## 锁定基线

| 角色 | 仓库 | 修订或版本 |
|---|---|---|
| 行为目标 | `deepseek-ai/deepseek-harness` | `9c2670d3bce5275e0d1610272958121af87787bb` |
| Harness 发布标签 | DeepSeek Harness | `0.2.2-rc.5` |
| Vendored 包 | `@deepseek-ai/cordis` | `4.1.0` |
| Core 与 loader 来源 | `cordiverse/cordis` | `0b96d9fd517b998e44e2209560c9e5f0671ce933` |
| Group、Timer 和 Logger Console | `cordiverse/cordis` | `01b396240ce47cf2779c40af9bc445bb748fe112` |
| HMR | `cordiverse/cordis` | `ed8a7755c26a27a72064a21dea036ad1d1d6833c` |

上游标签直接指向锁定提交。选择已审查的 rc.5；后续 0.2.3 alpha 标签位于其他提交。Windows 清单路径补丁从该提交重建为 `f4f0f3f8bb6dfb5aebf7767f4a1550a0401d8fc6`，所有平台使用同一派生树。

DSH vendor 的 V27 接受含冒号的显式条目 ID，嵌套查找仍按冒号拆分。DSH 原测试 `scripts/cordis-entry-commit.spec.ts` 验证该行为。Cordis rc.11 的原用例 `on an id containing the separator` 要求拒绝，此用例加载 rc.11 的 Loader；其余来源仓库用例继续使用 DSH vendor。两侧原始测试文件均原样执行。[Native 提交测试](../tests/Cordis.Composition.Tests/EntryCommitTests.cs) 同时核对挂载为 Active 与嵌套查找拒绝。

`upstream.lock.json` 是权威记录。DSH vendored 源码与来源仓库不同时，实现以 vendored 源码为准。代码行为、源码测试与上游文档属于不同证据类别。vendor README 作为[历史快照](reference/dsh-vendor-readme.snapshot.md)保留，其中也保留了原始本地链接。

## 更新基线

不得追随浮动分支。固定目标，检查影响已承诺原生能力的修改及必需依赖，补充能揭示行为差异的测试，并记录平台适配。保留不可变的历史清单；整个 DSH 路径清单仅用于发现遗漏，不是升级前置任务。正式基线更新前，须完成原生验证、相关源码对照、JIT / 静态 AOT trace，以及 Windows 和真实 Linux 的隔离包消费者验证。
