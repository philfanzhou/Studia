# 开放科目查询 (OpenSubjectQuery)

## 功能名称和一句话概括

开放科目查询 — 查询指定学生的开放科目列表，支持 `active_only` 过滤仅返回当前生效中的科目，供学生端和管理端使用。

## 核心用户故事

1. **学生查看自己的开放科目**：作为学生，我希望查看自己当前被授权的科目列表，以便了解可以做哪些科目的作业。

2. **管理员查看学生科目配置**：作为管理员，我希望查看任意学生的开放科目配置（含已过期），以便确认科目授权是否正确。

## 关键验收条件摘要

- AC-1：传入 `student_id` 与 `active_only=false` 时，返回该学生所有开放科目记录（含已过期），按科目编号排序。
- AC-2：传入 `active_only=true` 时，仅返回当前日期在 `open_start_date` 至 `open_end_date` 范围内的科目；`open_end_date` 为 NULL 视为永久有效。
- AC-3：`student_id` 格式无效时返回 `INVALID_ARGUMENT` 错误。
- AC-4：返回的每条记录包含 `id`、`subject`、`open_start_date`、`open_end_date`、`is_active` 字段，日期格式为 `yyyy-MM-dd`。

## 明确列出"范围外"（不做什么）

- 不处理用户认证与权限校验（由上层 API 网关负责）。
- 不提供分页查询（学生开放科目数量有限，无需分页）。
- 不提供按科目类型筛选的查询。
- 不修改任何数据。

## 文档索引

- [02-SPEC.md](./02-SPEC.md) — 详细需求与验收标准清单
- [03-DESIGN.md](./03-DESIGN.md) — 架构设计、接口签名与数据流
- [04-TASKS.md](./04-TASKS.md) — 开发/验证任务列表
- [05-TESTS.md](./05-TESTS.md) — 单元测试与集成测试计划
- [06-CONVENTIONS.md](./06-CONVENTIONS.md) — 约定与规范
