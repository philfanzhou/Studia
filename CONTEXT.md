# Learner

## Tutoring

A **Tutoring Conversation** groups a student's questions, ordered references to Shared Originals, answers and follow-ups across changes of answer agent. It owns one title. Refining the title after the first completed attempt leaves the conversation revision unchanged.

A **Soft-deleted Tutoring Conversation** is hidden from learners and agents. Studia retains its title, attempts, original holds and ordering for administrator recovery. Hiding or restoring it does not advance its revision or modify published analysis reports.

A **Tutoring Attempt** records one admitted question and its outcome. Retrying preserves the earlier attempt and only completed turns advance the conversation revision.

A **Tutoring Review** is an attempt that checks an earlier answer in the same conversation. It asks nothing new and leaves the original answer in place.

## Learning analysis archive

An **Exercise homework link** identifies one ordinary Exercita assignment made from one learner-visible exercise PDF in a particular revision. A reservation supports retry and only a confirmed link identifies assigned work.

**Analysis Report**: A dated assessment of one learner in one subject with its evidence and suggested direction. The underlying homework, exam, mistake and tutoring records retain their own owners.

**Report Revision**: A preserved version of an assessment with the reason for change and the materials for that version. A later assessment can cite it without replacing it.

Learner 定义学生身份、学习范围和学生侧学习图片采集。它不拥有认证账户、错题或作业生命周期。

## Language

**Student**:
参与学习活动并拥有学习档案的主体。
_Avoid_: Account、User

**Account Mapping**:
Account 与 Student 之间的授权关联，使一个认证账户能够进入学生上下文。
_Avoid_: Credential、Staff Membership

**Open Subject**:
Student 当前可参与学习活动的 Subject。
_Avoid_: Subject Assignment、Question Tag

**Login Quote**:
学生登录页轮换池中的一句激励语；启用的激励语中每次随机显示一句。它是展示内容，不属于 Student 的学习档案。
_Avoid_: Slogan、Banner、Notification

**Upload Record**:
A batch of learning images saved by the legacy student upload flow. Student owns historical record queries and management. Emenda creates extraction tasks for new worksheet photos.
_Avoid_: Mistake Item、Homework、Document File

**Shared Original**:
A stable student-scoped image identity. The immutable input SHA-256 controls duplicate admission. A revision and content SHA-256 identify the current bytes. A conversation and an Emenda job can independently hold the same original. Neither attachment creates or appends an Upload Record; historical records retain their existing paths.
_Avoid_: Upload Record, public URL, access token

**Exam Archive**:
A learner's named, dated exam with its subject, ordered original pages, and optional score. Pages hold independent references to Shared Originals. An explicit analysis may link the exam to an Emenda task. The exam survives task review or removal.
_Avoid_: Upload Record, Homework Submission, Mistake Item

**Image Fingerprint**:
学习图片的内容身份，用于识别同一图片在采集生命周期中的重复出现。
_Avoid_: Image Path、Upload Record

**Upload Content Revision**:
Student 发布的一版有序图片描述的来源身份；学生归属、图片路径、类型、顺序或旋转变化产生新身份，普通元数据变化保持身份。它不保留历史，也不冻结来源内容。
_Avoid_: Version、Image Fingerprint、Processing Cursor、Snapshot

**Acquired Source Snapshot**:
被显式取得的一份完整来源描述，其学生归属、图片描述与源图在 Learner 内保持不可变及受保护引用；未消费时冻结当前内容，消费后永久归档保护。它不代表 Mistake 的业务领取、目标复制、完成确认或可释放证明。
_Avoid_: Processing、Content Revision、Lease、Acknowledgement

**Archived Protected Snapshot**:
已完成条件消费而仍永久保留原来源内容与对象引用的历史快照。它允许当前采集内容继续处理，但不表示对象释放或可清理。
_Avoid_: Source Release、Garbage Collection

**Source Handoff Receipt**:
原完整来源条件消费的不可变提交证明，不随当前采集内容后续编辑或删除变化。
_Avoid_: Current Upload Record、HTTP Success

**Listening Pass**:
一次录音从开始或循环起点到本遍结束的独立收听；暂停可继续，离开后重听与下一遍重新判断有效性。时长按实际播放过的内容长度计算，不随播放速度折算。

**Listening Check-in Day**:
按服务端北京时间归属的一日听课文统计，累计有效时长严格超过十分钟才完成打卡；一次收听全部归入开始日。新版按逐遍内容时长统计；日历启用后的旧版收听按原有效性规则和实际播放时长兼容计入。

Emenda owns worksheet photo intake and exam archives. Studia supplies learner identity and account mapping.

## Homework image boundary

Exercita manages the full lifetime of homework files. Studia retains learner history and tutoring originals. Old homework copies in the learner bucket are recovery material only.
