# OssPathQuery — 架构与设计 (DESIGN)

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── docs/modules/OssManagement/OssPathQuery/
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
│   │       └── ImageFingerprintRepository.cs  # GetAllOssPathsAsync 实现
│   └── Service/
│       └── StudentManagementGrpcServiceImpl.cs  # GetRegisteredOssPaths gRPC 实现
```

### 1.1 文件职责精确到每个文件

| 文件 | 职责 | 不得变更的公共 API |
|------|------|--------------------|
| `ImageFingerprintRepository.cs` | 实现 `GetAllOssPathsAsync`，查询 `image_fingerprint` 表的去重 `oss_path` | `GetAllOssPathsAsync` 签名 |
| `StudentManagementGrpcServiceImpl.cs` | gRPC 入口，调用 `GetAllOssPathsAsync` 并映射为 proto 响应 | `GetRegisteredOssPaths` 方法签名 |

---

## 2. 关键接口签名与数据结构

### 2.1 gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc GetRegisteredOssPaths(Empty) returns (GetRegisteredOssPathsResponse);

message GetRegisteredOssPathsResponse {
  repeated string paths = 1;
}
```

### 2.2 仓储接口

```csharp
// src/Domain/Repositories/IImageFingerprintRepository.cs
public interface IImageFingerprintRepository
{
    // ... 其他方法
    Task<List<string>> GetAllOssPathsAsync();
}
```

### 2.3 仓储实现

```csharp
// src/Database/Repositories/ImageFingerprintRepository.cs
public async Task<List<string>> GetAllOssPathsAsync()
{
    return await _dbContext.Set<ImageFingerprintEntity>()
        .Select(f => f.OssPath)
        .Distinct()
        .ToListAsync()
        .ConfigureAwait(false);
}
```

### 2.4 依赖注入链

| 类型 | 来源 |
|------|------|
| `StudentManagementGrpcServiceImpl` | 构造函数注入 `IImageFingerprintRepository` |
| `IImageFingerprintRepository` | 由 DI 提供 → 实现为 `ImageFingerprintRepository` (Scoped) |

---

## 3. 数据流描述

### 3.1 获取已注册路径

```
[Caller: gRPC Client]
    │
    ▼
StudentManagementGrpcServiceImpl.GetRegisteredOssPaths(request, context)
    │
    ├─ 1. 调用 IImageFingerprintRepository.GetAllOssPathsAsync()
    │     └─ SQL: SELECT DISTINCT oss_path FROM image_fingerprint
    │
    ├─ 2. 将 List<string> 映射为 GetRegisteredOssPathsResponse.Paths
    │
    └─ 3. 返回 GetRegisteredOssPathsResponse
```

---

## 4. 错误处理策略

| 错误场景 | 处理方式 | 返回值 / 异常 |
|----------|----------|----------------|
| `GetAllOssPathsAsync` 抛出数据库异常 | 冒泡给 gRPC 框架 | 转为 gRPC Internal 错误 |
| 无已注册路径 | 正常返回空列表 | `Paths` 列表为空 |

---

## 5. 依赖的外部模块接口

| 接口 | 提供方 | 本模块用到的方法 |
|------|--------|------------------|
| `IImageFingerprintRepository` | 本仓库 Domain | `GetAllOssPathsAsync` |

---

## 6. 可测试性设计

### 6.1 外部依赖通过接口注入

- `IImageFingerprintRepository` 为接口，可被 Moq 完全替代。
- `StudentManagementGrpcServiceImpl` 构造函数公开，测试中可直接注入 mock。

### 6.2 数据库索引验证

- `idx_image_fingerprint_oss_path` 索引需在集成测试中验证存在且被命中。

### 6.3 禁止的反模式

- 禁止在 gRPC 实现中直接访问 `StudentDbContext`；必须通过 `IImageFingerprintRepository`。
- 禁止在仓储中做业务逻辑（如过滤特定桶路径）；仅做数据查询。
