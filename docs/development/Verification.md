# Verification

From the repository root, run `dotnet build src/Studia.sln -c Release`. Set `STUDENT_SCAN_TEST_CONNECTION` to a dedicated PostgreSQL 15 admin connection and run `python3 tests/run_student_tests.py Release`. The fixtures create isolated databases and drop them on completion. CI runs the full suite, verifies every result (allowing only the environment-gated Shared42 skip) and uploads the TRX report, checks deployment inputs and builds the container. The runtime readiness endpoint is `GET /health`.

## Shared42 cross-process check

Run the [platform probe](https://gitee.com/philfanzhou/Ruoyu.Study/tree/master/tests/integration/scripts/shared-originals) separately with the Release test DLL, a restored Portal test project and an AI Tutor checkout with dependencies installed. Use the managed tutoring version of both fixtures. The coordinator sets the temporary credentials, identifiers and rendezvous directory. Use a disposable PostgreSQL 15 cluster reachable only by local socket or loopback.

The probe checks two conversations and a follow-up against Studia's execution and image tables. The model stub sees the expected bytes while the stored questions retain MIME markers. A second upload of the same bytes conflicts. An explicit link grants one Emenda job access without creating an upload record or another file. The unrelated holder stays denied. This uses the real Studia endpoints with a synthetic job identity and does not start an Emenda worker.

## 文档影响与验证

- **判断影响。** 对照需求、实际改动和测试，从[模块](../modules/README.md)和[集成文档](../Integration/README.md)分清本服务保存的数据与转发的请求，追查门户和上游契约。行为、契约、数据结构、配置或验证方式变化时，在同一变更中更新对应权威文档和相关示例，其他位置仅引用。纯重构或补测试通常只需检查引用。
- **检查导航。** 按用户操作或调用步骤查找入口。仅当导航遗漏或误导时更新相关索引或已有功能地图。跨仓未同步时指出受影响的仓库和入口。
- **独立复核。** 按文档操作，用对应版本的测试或实际运行结果核实结论。涉及数据归属时，沿请求核对实际写入方和重新读取的结果。
- **修复与复验。** 文档过期就修正。实现偏离已批准的约定时保留约定，在任务范围内修复缺陷，超出范围则报告。修复后复查引用并重跑相关验证，交付时简述判断依据、结果和未验证范围。
