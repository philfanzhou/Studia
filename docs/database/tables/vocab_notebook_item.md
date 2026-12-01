# vocab_notebook_item — 学生生词本条目

## 基本信息

- 表名：`vocab_notebook_item`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabNotebookItemEntity`
- 模块：[Notebook](../../modules/VocabularyLearning/Notebook.md)
- 决策：[ADR-0027](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0027-vocabulary-notebook-and-lexarbor-submissions.md)

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | PK | 条目 ID |
| student_id | UUID | NOT NULL, FK | → `student_profile(id)` ON DELETE CASCADE |
| word_key | TEXT | NOT NULL | Lexarbor 单词比较键（与记忆卡相同） |
| meaning_key | TEXT | NOT NULL | Lexarbor 释义比较键（与记忆卡相同） |
| word / part_of_speech / meaning | TEXT | word、meaning NOT NULL | 显示快照 |
| status | SMALLINT | NOT NULL | 1 = Ready（指向 Lexarbor 释义），2 = Pending（指向审核中的投稿），3 = Rejected (the submission was rejected; kept with the reason and not learned) |
| book_id / word_id / meaning_id | TEXT | NULL | Ready 时的 Lexarbor 定位 |
| submission_id | TEXT | NULL | Pending 时的 Lexarbor 投稿 ID; Rejected keeps the rejected submission's ID |
| added_by | SMALLINT | NOT NULL | 1 = 学生，2 = 教师 |
| added_by_teacher_id | UUID | NULL | 教师加入时的教师 ID |
| added_at / updated_at | TIMESTAMPTZ | NOT NULL | 加入时间 / 更新时间 |
| review_comment | TEXT | NULL | Lexarbor's reason for a rejected submission, or its note on a revised item, trimmed and at most 500 characters; null on other items or when none was given. Added by `AddVocabularyNotebookRejection` |
| original_word / original_part_of_speech / original_meaning | TEXT | NULL | The revised mark: the text entered before review approved the submission with changed text; null on other items. Not backfilled. Added by `AddVocabularyNotebookRevision` |

## 约束与索引

- `CK_vocab_notebook_item_location`：Ready 必须有三项定位且无投稿 ID；Pending and Rejected need a submission ID and no location.
- `CK_vocab_notebook_item_review_comment`: `review_comment` is null unless the status is Rejected, or the item is Ready with `original_word` set (a revised item).
- `CK_vocab_notebook_item_original`: the three original columns are all null, or the item is Ready with `original_word` and `original_meaning` set.
- `CK_vocab_notebook_item_added_by`：学生加入无教师 ID，教师加入必须有教师 ID。
- 唯一索引 `IX_vocab_notebook_item_student_id_word_key_meaning_key`。
- 索引 `IX_vocab_notebook_item_student_id_added_at`（按加入先后取新词）。

## Family source

`20261115000000_AddVocabularyNotebookFamily` adds nullable text columns `family_source_word_key`, `family_source_word`, `family_source_word_id`, `family_relation_type` and `family_direction`. They are either all null or all populated on a Ready item with a non-self relationship. The direction is `incoming` or `outgoing`. `20261115010000_AddVocabularyLinkedReview` extends the check from the four derivation types to include all seven supported inflections.

`family_only` is a boolean with default false. It is true for words added solely through family expansion. A manually added meaning with an attached source remains false. The former partial unique index on student ID and word key is removed by `AddVocabularyNotebookSources`; family-only items with distinct meaning keys can share a spelling. The ordinary item key is still student ID, word key and meaning key.

`20261116020000_AddVocabularyFamilyMeaningPair` adds nullable text columns
`family_relation_id`, `family_source_meaning_id` and `family_source_book_id`.
They are all null for word-level provenance or all populated for a confirmed
pair. The existing source word ID completes the source reference. The item's
`book_id`, `word_id` and `meaning_id` store the exact target reference.


## Multiple family sources

`20261117000000_AddVocabularyNotebookSources` adds `vocab_notebook_family_source`.
The legacy family columns remain a compatibility projection and migration input;
new reads and writes use the source rows. Existing item columns, keys and timestamps
are unchanged by migration.

| Column | Type | Meaning |
| --- | --- | --- |
| id | UUID, PK | Source row identity |
| notebook_item_id | UUID, FK | Owning item; deletion cascades |
| source_word_key / source_word / source_word_id | TEXT, required | Source spelling and catalog word |
| relation_type / direction | TEXT, required | Supported derivation or inflection, incoming or outgoing |
| relation_id | TEXT, nullable | Catalog relation ID; null only for legacy word-level provenance |
| source_book_id / source_meaning_id | TEXT, required | Exact confirmed source; both empty for unverified word-level provenance |
| target_book_id / target_word_id / target_meaning_id | TEXT, required | Exact target for this relationship |

`IX_vocab_notebook_family_source_identity` uniquely identifies a source by item,
source word, type, direction, target reference and source book/meaning. The shape
check requires nonempty display and target fields, supported types and directions,
and a relation ID with every confirmed pair. A confirmed pair can upgrade a
word-level annotation. Multiple relations for one meaning share its item and card;
different meanings retain separate items. Counts and learning quotas stay word-based.
