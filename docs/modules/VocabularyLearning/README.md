# Vocabulary learning gateway

Student provides the existing student and teacher HTTP contracts and provisions the Student profile UUID in the bound Lexarbor store. Lexarbor owns plans, questions, grading, FSRS scheduling, cards, review history, notebooks and statistics. The Portals enforce account and teacher authorization before calling Student.

See [deployment](../../development/Deployment.md#lexarbor-business-api-keys), the [handoff procedure for older installations](../../development/LearningHandoff.md) and [ADR-0033](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0033-lexarbor-learner-handoff.md). The older module specifications describe the learning contracts transferred to Lexarbor.

The gateway also forwards the four learner-scoped [unit practice operations](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/Vocabulary/UnitPractice.md). Lexarbor owns the session snapshot, scoring and retry rounds.

## Class roster summary

The Teacher Portal can send `POST /api/vocabulary/roster/summary` with `{"studentIds":[...]}` after resolving the teacher's managed learners. Supply 1–100 distinct, non-empty UUIDs. Student checks the destination and every profile/route in one transaction, holds the profile locks while forwarding and sends one read to the bound Lexarbor learning store. A missing or unprovisioned route makes the batch unavailable (503). The individual route retains first-use provisioning. See the [Teacher roster](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/teacher_portal/docs/modules/DailyRoster.md) for retry and partial-result behavior.

## Book screening

The learner gateway forwards GET and POST on `students/{id}/screening`, GET on `screening/candidates` and POST on `screening/reviews/next`, `screening/{taskId}/next` and `screening/{taskId}/answers`. These routes use the same profile provisioning, caller credential and store binding as daily study. Lexarbor owns the current book selection and durable progress for paused books.
