# OssObjectDelete — 架构与设计 (DESIGN)

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── docs/modules/OssManagement/OssObjectDelete/
│   ├── 01-FEATURE.md
│   ├── 02-SPEC.md
│   ├── 03-DESIGN.md               ← 本文件
│   ├── 04-TASKS.md
│   ├── 05-TESTS.md
│   └── 06-CONVENTIONS.md
│
├── src/
│   ├── Database/
│   │   └── Repositories/
│   │       └── ImageFingerprintRepository.cs  # RemoveByOssPathAsync 实现
│   └── Service/
│       └── StudentManagementGrpcServiceImpl.cs  # DeleteOssObject gRPC 实现
```

### 1.1 文件职责精确到每个文件

| 文件 | 职责 | 不得变更的公共 API |
|------|------|--------------------|
| `StudentManagementGrpcServiceImpl.cs` | gRPC 入口，编排指纹清理 → 保存 → OSS 删除流程 | `DeleteOssObject` 方法签名 |
| `ImageFingerprintRepository.cs` | 实现 `RemoveByOssPathAsync`，删除指定 `oss_path` 的指纹记录 | `RemoveByOssPathAsync` 签名 |

---

## 2. 关键接口签名与数据结构

### 2.1 gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc DeleteOssObject(DeleteOssObjectRequest) returns (BoolResponse);

message DeleteOssObjectRequest {
  string object_path = 1;
}

message BoolResponse {
  bool success = 1;
  string error_message = 2;
}
```

### 2.2 仓储接口

```csharp
// src/Domain/Repositories/IImageFingerprintRepository.cs
public interface IImageFingerprintRepository
{
    // ... 其他方法
    Task RemoveByOssPathAsync(string ossPath);
}
```

### 2.3 仓储实现

```csharp
// src/Database/Repositories/ImageFingerprintRepository.cs
public async Task RemoveByOssPathAsync(string ossPath)
{
    var entities = await _dbContext.Set<ImageFingerprintEntity>()
        .Where(f => f.OssPath == ossPath)
        .ToListAsync()
        .ConfigureAwait(false);
    _dbContext.Set<ImageFingerprintEntity>().RemoveRange(entities);
}
```

### 2.4 IOssService 相关方法

```csharp
// Ruoyu.Study.Common/Oss/S3OssService.cs
public interface IOssService
{
    Task<bool> DeleteAsync(string objectPath);
    // ... 其他方法
}
```

### 2.5 依赖注入链

| 类型 | 来源 |
|------|------|
| `StudentManagementGrpcServiceImpl` | 构造函数注入 `IImageFingerprintRepository`、`IOssService`、`IUnitOfWork`、`ILogger<StudentManagementGrpcServiceImpl>` |
| `IImageFingerprintRepository` | 由 DI 提供 → `ImageFingerprintRepository` (Scoped) |
| `IOssService` | 由 DI 提供 → `S3OssService` 或 `LocalFileOssService` (Singleton) |
| `IUnitOfWork` | 由 DI 提供 → `StudentDbContext` |

---

## 3. 数据流描述

### 3.1 删除对象

```
[Caller: gRPC Client]
    │
    ▼
StudentManagementGrpcServiceImpl.DeleteOssObject(request, context)
    │
    ├─ 1. 校验 request.ObjectPath 非空
    │     └─ 空白 → throw RpcException(InvalidArgument)
    │
    ├─ 2. 清理指纹数据（try/catch 静默容错）
    │     ├─ _fingerprintRepository.RemoveByOssPathAsync(objectPath)
    │     └─ _unitOfWork.SaveChangesAsync()
    │     └─ 异常被静默捕获，不阻塞后续流程
    │
    ├─ 3. 删除 OSS 对象
    │     └─ _ossService.DeleteAsync(objectPath)
    │
    └─ 4. 返回 BoolResponse
          ├─ deleted=true  → { Success=true, ErrorMessage="" }
          └─ deleted=false → { Success=false, ErrorMessage="Failed to delete object" }
```

---

## 4. 错误处理策略

| 错误场景 | 处理方式 | 返回值 / 异常 |
|----------|----------|----------------|
| `object_path` 为空 | 抛 `RpcException` | `StatusCode.InvalidArgument, "object_path is required"` |
| 指纹清理异常 | `try/catch` 静默捕获 | 不影响 OSS 删除流程，不记录日志 |
| `IOssService.DeleteAsync` 返回 false | 正常返回 | `BoolResponse { Success=false, ErrorMessage="Failed to delete object" }` |
| `IOssService.DeleteAsync` 抛出异常 | 冒泡给 gRPC 框架 | 转为 gRPC Internal 错误 |

---

## 5. 依赖的外部模块接口

| 接口 | 提供方 | 本模块用到的方法 |
|------|--------|------------------|
| `IImageFingerprintRepository` | 本仓库 Domain | `RemoveByOssPathAsync` |
| `IUnitOfWork` | 本仓库 Domain | `SaveChangesAsync` |
| `Ruoyu.Study.Common.Oss.IOssService` | `Ruoyu.Study.Common.Oss` 包 | `DeleteAsync` |

---

## 6. 可测试性设计

### 6.1 外部依赖通过接口注入

- `IImageFingerprintRepository`、`IOssService`、`IUnitOfWork` 全部为接口，可被 Moq 完全替代。
- `StudentManagementGrpcServiceImpl` 构造函数公开，测试中可直接注入 mock。

### 6.2 指纹清理容错可验证

- 测试中可让 `RemoveByOssPathAsync` 抛出异常，验证 OSS 删除仍被执行。

### 6.3 禁止的反模式

- 禁止在 gRPC 实现中直接访问 `StudentDbContext`；必须通过 `IImageFingerprintRepository` 和 `IUnitOfWork`。
- 禁止吞掉 OSS 删除异常；应冒泡给调用方。
