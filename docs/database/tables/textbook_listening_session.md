# textbook_listening_session — 听课记录表

## 基本信息

- 表名：`textbook_listening_session`
- 所属数据库：`ruoyu_study_student`
- 实体类：`TextbookListeningSessionEntity`
- 模块：[TextbookAudio](../../modules/TextbookAudio.md#listening-records)
- 决策：[ADR-0022](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0022-textbook-listening-records.md)

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | NOT NULL, PK | 一次录音收听，浏览器在开始播放时生成 |
| visit_id | UUID | NOT NULL | 同一次进入听课文（同一学生）的记录共享 |
| student_id | UUID | NOT NULL, FK | 学生 ID，随学生档案级联删除 |
| document_id | UUID | NOT NULL | Doctheca 文档（书）ID |
| scope_node_id | UUID | NOT NULL | 学生选择的课文节点（Unit 或 Section） |
| node_id | UUID | NOT NULL | 录音直接挂接的节点；等于 scope_node_id 或其子孙 |
| audio_id | UUID | NOT NULL | Doctheca 录音 ID |
| document_title | TEXT | NOT NULL | 创建时的书名快照 |
| scope_path | TEXT | NOT NULL | 创建时所选课文的路径快照，例如 `Unit 1` |
| node_path | TEXT | NOT NULL | 创建时录音所在节点的路径快照，例如 `Unit 1 > Section A` |
| level_name | TEXT | NOT NULL | 录音所在节点的层级名快照 |
| file_name | TEXT | NOT NULL | 录音文件名快照 |
| listened_ms | BIGINT | NOT NULL | 实际播放的真实时长（毫秒），只增不减 |
| max_position_ms | BIGINT | NOT NULL | 播到的最远位置（毫秒），只增不减 |
| duration_ms | BIGINT | NULL | 录音时长（毫秒），首次得知后不再改写 |
| completed | BOOLEAN | NOT NULL | 是否播完过，一旦为 true 不再改回 |
| started_at | TIMESTAMPTZ | NOT NULL | 服务端开始时间：首次上报时刻减去首次上报的收听时长 |
| updated_at | TIMESTAMPTZ | NOT NULL | 最后一次上报时间 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_textbook_listening_session | (id) | 主键 | |
| IX_textbook_listening_session_student_id_started_at | (student_id, started_at) | B-tree | 按学生和时间统计 |
| IX_textbook_listening_session_visit_id | (visit_id) | B-tree | 按一次进入汇总 |

## 约束

- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE

## 视图 textbook_listening_effective_session

返回本表全部列，加上 `visit_listened_ms`（同一 visit_id 与学生的 listened_ms 之和）和 `effective`：
`listened_ms >= 5000 AND visit_listened_ms >= 30000`。即同一次进入累计实际播放不足 30 秒的全部无效，单条录音播放不足 5 秒也无效。数据分析只统计 `effective` 为 true 的行。

## 业务规则

- 第一次上报由 Student 向 Doctheca 核对内容并写入快照；之后的上报只更新进度，不再调用 Doctheca。
- 首次上报的 listened_ms 最多 15000；之后的值取已有值与“上报值、started_at 起真实时长 + 5000”二者较小者中的较大者，单条语句完成，并发或乱序上报安全。
- 同一 id 只属于一个学生、一次进入和一条录音；不一致的上报返回 409，不改动记录。
- 本表只提供原始数据，不做聚合。
- 日历启用时刻起开始的记录，由数据库触发器在同一事务中同步到日历表；升级时幂等补入已保存的同范围记录。保留原始时间、快照与有效性规则，重复上报不重复累计；见 [ListeningCalendar](../../modules/ListeningCalendar.md#storage-and-migration)。

## 迁移

- `20261025000000_AddTextbookListeningSessions`，见 [migrations.md](../migrations.md#听课记录迁移与回退)。
