# Homework images moved to Exercita

Exercita owns staging, promotion, assignment cleanup, thumbnails, practice returns and image reads. The portal sends homework images to Exercita. Studia no longer provides the staging, promotion, compensation, practice or homework content routes under `/api/oss`. The learner presigning API rejects the former submission, assignment and staging prefixes.

Deploy this version **after** the Exercita image migration and both portal API switches. Keep the old private objects intact through the rollback period. Reverse-copy new and changed images with digest verification before rolling readers back. See [Homework integration](../Homework/README.md).
