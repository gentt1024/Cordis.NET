# Porting Cordis to .NET

English | [中文](porting.zh.md)

Cordis.NET ports the vendored Cordis runtime and the general application infrastructure within the repository's agreed scope. The DSH revision in the [upstream lock](../upstream.lock.json) defines the behavior to port. Origin repositories explain ancestry. The [compatibility guide](compatibility.md) describes what consumers can use today.

## Follow the upstream operation

Start at a production caller. Find the implementation that owns the state and the original test, including any helper that establishes the order of operations. Reuse upstream code when the language, packaging and license permit it. Preserve the license, revision and any local patch. For a translation, use idiomatic .NET while keeping the algorithm recognizable. Identify who publishes state, who can observe it, and who unwinds it on failure or exit.

For example, when a service changes, compare which dependency predicates run, which binding the consumer receives, and when the provider becomes visible. Two implementations can both finish with an active consumer while one calls an unrelated predicate or publishes a service too early. Preserve the individual actors, intermediate observations and negative assertions that distinguish those outcomes.

## Decide when to adapt

Identify the constraint. A runtime bug can disappear in a later release. A CLR type or resource-lifetime rule may persist. An SDK restriction may apply only to authoring tools. A policy chosen by this project needs its own justification. Compare a direct translation, the smallest adaptation within the existing owner, and the cost of explicitly leaving a case unsupported. Document which callers are affected and what would justify reconsideration. Take the same care with stronger guarantees, such as extending rollback to operations already completed. Preserve authorization, integrity and ownership at the boundaries that require them.

Ordinary ports and corrections to an established contract use normal PR review. Discuss public API changes, intentional semantic differences and material changes to guarantees or support in the existing compatibility issue **or** PR before implementing them. A shipped API or test identifies a migration obligation to investigate. It cannot establish fidelity on its own. Identify affected consumers and persisted data when a correction changes their behavior.

## Review and maintain the evidence

An independent reviewer derives the expected behavior from the pinned caller and original assertions, then checks the implementation, counterexample and gaps. Identify author self-review as such. For an intentional change to guarantees, public contracts or support, the maintainer records acceptance, rejection or the evidence still needed in the existing issue or PR, with the scope of the decision.

For a behavior change, link the fixed upstream source, the .NET owner and the assertion that distinguishes the old behavior. If the source, its tests and the documentation disagree, describe the conflict. Say which assertions you inspected, what ran on each side, and what remains untested. Keep the identity of any adapted execution checkout with its result. The existing [validation guide](validation.md) specifies the checks.

Use the [difference register](porting-differences.md) for material open questions and decisions. Keep the reasoning in the existing issue or PR and link its outcome under the same ID. Update the compatibility guide when the supported behavior changes. Revisit a decision when the upstream mechanism, platform limitation, consumer evidence or measured cost changes.

For an upgrade, compare the affected production paths and original tests at two fixed revisions. Identify retained, changed, added and removed behavior, and review existing adaptations. A feature that follows the candidate ahead of promotion needs an explicit scope and separate evidence. The existing [baseline update procedure](upstream.md#updating-the-baseline) governs promotion.
