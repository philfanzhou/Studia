# Mistake 服务身份

Student 使用本地 `MistakeService` scheme 验证 Mistake Host 签发的短期 JWT；不联系 SignaCore、Authority、JWKS 或 Identity 数据库。[ADR-0014](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0014-mistake-student-local-service-identity.md) 记录边界与选择。

## HTTP 合同

该身份现在只授予 Emenda 一项能力：为抽取任务持有、读取和释放学生共享原图（见 [共享原图](../../modules/ImageUpload/ImageUploadSubmit.md)）。

| 路由 | scope |
|---|---|
| `POST /api/students/{studentId}/emenda-jobs/{jobId}/originals` | `originals.hold` |
| `GET /api/students/{studentId}/emenda-jobs/{jobId}/originals/{imageId}` | `originals.hold` |
| `DELETE /api/students/{studentId}/emenda-jobs/{jobId}/originals/{imageId}` | `originals.hold` |

只有 RS256、RSA ≥2048、已登记 kid、正确签名/issuer/audience/subject、唯一有效 iat/nbf/exp 和对应 scope 可以访问。寿命 `exp-iat` 必须为 1–60 秒，iat 不得晚于当前时间加 5 秒，nbf/exp 验证容许 5 秒偏差。默认 issuer=`urn:ruoyu:mistake`、audience=`urn:ruoyu:student-integration`、subject=`ruoyu.mistake`，可配置为双方相同的非空无空白值。scope 为空格分隔能力集合。未知 kid 不尝试其他 ring 钥匙，用户 admin 角色不授予服务能力。

无效或缺失凭据返回 401，缺少 scope 返回 403；两种失败都不进入业务处理，也不返回令牌或钥匙细节。没有公钥 ring 时上述路由一律 401。Portal 的 `GET /api/accounts/{accountId}/students` 保持原有匿名内部合同。

扫描（`uploads.scan`）、处理后移除（`uploads.remove`）、退回回查与回执（`uploads.return`）、来源快照（`uploads.snapshot`）、来源交接（`uploads.handoff`）和专用账户查询（`accounts.read`）路由已于 2026-11-30 删除：Emenda #23 已删除对端，相关数据表为空。

## 启动快照

| `Student:Integration:Mistake:` 后缀 | 说明 |
|---|---|
| `Issuer` / `Audience` / `Subject` | 上述固定默认值；显式空值非法 |
| `PublicKeys:<index>:KeyId` | 唯一，1–128 个字母、数字、`.`、`_`、`-` |
| `PublicKeys:<index>:PublicKeyPath` | PEM RSA 公钥文件路径 |

重复/非法 kid、缺文件、私钥混入、弱公钥、空 issuer/audience/subject 均启动失败，只报配置键。配置/文件变更须重启，不允许运行中静默降级。旧的 `RequireAuthentication`、`SourceSnapshots:Enabled`、`SourceHandoffsEnabled` 键已不再读取。传输、部署和轮换见 [部署文档](../../development/Deployment.md)。签发方现为外部仓库 Emenda（ADR-0031）。

## 验证

Student `MistakeServiceAuthenticationHttpTests` 在真实 Kestrel 上对三条 `originals.hold` 路由逐条检查令牌拒绝矩阵与业务零调用、scope、Portal 匿名合同、缺 ring、配置失败与公钥轮换。[部署验证](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/tests/deployment/README.md) 的 `test-service-identity-mounts.py` 覆盖 Student 公钥挂载。密钥和 JWT 仅在临时目录/内存，不提交或打印。
