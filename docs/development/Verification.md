# 验证

在仓库根目录执行 `dotnet build src/Studia.sln --configuration Release`。把 `STUDENT_SCAN_TEST_CONNECTION` 指向专用的 PostgreSQL 15 管理连接后，运行 `python3 tests/run_student_tests.py Release --allow-shared42-skip`。测试夹具会创建隔离数据库并在结束时删除。运行时就绪探针为 `GET /health`。

## 测试结果完整性校验

`tests/run_student_tests.py` 不再只相信测试运行器产出的 TRX：

1. 先执行 `dotnet test --list-tests --no-build` 独立发现当前构建的全部用例，作为预期集合；该步骤不执行测试。Theory 的每个参数化用例各占一条，显示名被截断后相同的多条用例按多重集计数。
2. 再执行 `dotnet test --no-build` 生成 `artifacts/student-test-results/results.trx`，并把运行标识、当前 git 提交、测试程序集路径与 SHA-256、起止时间、独立发现清单、环境/分片声明、报告摘要写入 `artifacts/student-test-results/verification-manifest.json`。
3. 调用 `tests/verify_student_test_results.py` 校验：报告必须结构完整且计数一致；每个环境的每个分片报告必须存在；结果集合必须与独立发现多重集完全相等（缺失、重复、多余或替换用例均拒绝）；同一环境内 `testId` 不得重复；参数化用例允许显示名相同但 `testId` 必须不同；报告时间戳、`codeBase`、提交与程序集摘要必须属于当前构建，报告文件摘要必须与清单一致。

配置或环境矩阵必须在清单的 `environments` 中显式声明；同一用例跨环境重复执行只有在环境名各自声明且每个环境独立通过完整校验时才允许。缺少任何声明的分片报告都会被拒绝。也可单独运行校验器：

```sh
python3 tests/verify_student_test_results.py artifacts/student-test-results/verification-manifest.json --expected-commit "$(git rev-parse HEAD)"
```

仅 `Shared42IntegratedProbeStudent.EmendaAndChatsShareOriginalWithoutUploadIntake` 允许因环境门控跳过，且必须有显式依据：默认情况下该跳过会被拒绝，除非运行器传入 `--allow-shared42-skip` 显式豁免，或通过 `--shared42-evidence` 提供 `tests/run_shared42_probe.py` 生成的通过回执。若设置了 `SHARED42_DIR`，该用例必须实际执行并通过。其余任何跳过、失败或非预期状态都会使校验失败。CI 运行 `python3 tests/run_student_tests.py Release --allow-shared42-skip`，上传 TRX 与 `verification-manifest.json`，并运行下面的反例测试。

反例测试只使用临时目录与合成 TRX/清单，不需要构建、Docker 或 PostgreSQL：

```sh
python3 -m unittest discover -s tests/verification -p 'test_*.py'
```

## Shared42 跨进程检查

平台探针仍需按 [platform probe](https://gitee.com/philfanzhou/Ruoyu.Study/tree/master/tests/integration/scripts/shared-originals) 单独运行，需要 Release 测试 DLL、已恢复依赖的 Portal 测试项目、已安装依赖的 AI Tutor 检出、两者的托管辅导版夹具，以及仅监听本地套接字或回环地址的可销毁 PostgreSQL 15 集群。协调器负责设置临时凭据、标识符与会合目录。

Studia 侧提供专项入口 `python3 tests/run_shared42_probe.py Release`：它要求 `SHARED42_DIR`、`SHARED42_STUDENT`、`SHARED42_PORTAL_KEY` 已设置且协调器目录存在，只发现并运行 Shared42 筛选用例，要求该用例实际通过而不是跳过，校验报告后生成 `artifacts/shared42-test-results/shared42-probe-result.json` 回执。该入口不会自行启动 Portal、AI Tutor 或数据库；缺少外部协调器时以非零状态退出，不会把未执行写成通过。普通套件在没有协调器时通过上述 `--allow-shared42-skip` 显式豁免跳过该用例，CI 目前即采用这种方式；需要将专项探针接入 CI 仍需提供外部对端与可销毁 PostgreSQL 15 环境。

探针检查两个会话和一次追问对 Studia 执行表与图片表的写入：模型桩看到预期字节，而存储的题目保留 MIME 标记；同一字节的第二次上传冲突；显式关联允许一个 Emenda 作业访问而不创建上传记录或新文件；无关的持有者仍被拒绝。该检查使用真实 Studia 端点和合成作业身份，不启动 Emenda worker。

## 文档影响与验证

- **判断影响。** 对照需求、实际改动和测试，从[模块](../modules/README.md)和[集成文档](../Integration/README.md)分清本服务保存的数据与转发的请求，追查门户和上游契约。行为、契约、数据结构、配置或验证方式变化时，在同一变更中更新对应权威文档和相关示例，其他位置仅引用。纯重构或补测试通常只需检查引用。
- **检查导航。** 按用户操作或调用步骤查找入口。仅当导航遗漏或误导时更新相关索引或已有功能地图。跨仓未同步时指出受影响的仓库和入口。
- **独立复核。** 按文档操作，用对应版本的测试或实际运行结果核实结论。涉及数据归属时，沿请求核对实际写入方和重新读取的结果。
- **修复与复验。** 文档过期就修正。实现偏离已批准的约定时保留约定，在任务范围内修复缺陷，超出范围则报告。修复后复查引用并重跑相关验证，交付时简述判断依据、结果和未验证范围。
