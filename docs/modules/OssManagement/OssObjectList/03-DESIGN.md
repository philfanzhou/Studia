# OssObjectList — 架构与设计 (DESIGN)

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── docs/modules/OssManagement/OssObjectList/
│   ├── 01-FEATURE.md
│   ├── 02-SPEC.md
│   ├── 03-DESIGN.md               ← 本文件
│   ├── 04-TASKS.md
│   ├── 05-TESTS.md
│   └── 06-CONVENTIONS.md
│
├── src/
│   └── Service/
│       └── StudentManagementGrpcServiceImpl.cs  # ListOssObjects gRPC 实现
│
└── (IOssService 位于 ruoyu.common 包)
    └── Ruoyu.Study.Common/Oss/S3OssService.cs  # IOssService 接口 + S3OssService 实现
```

### 1.1 文件职责精确到每个文件

| 文件 | 职责 | 不得变更的公共 API |
|------|------|--------------------|
| `StudentManagementGrpcServiceImpl.cs` | gRPC 入口，将 proto 请求映射为 `IOssService` 调用，将结果映射为 proto 响应 | `ListOssObjects` 方法签名 |
| `S3OssService.cs`（ruoyu.common） | `IOssService` 接口定义 + S3 实现 + `LocalFileOssService` 实现 | `ListObjectsWithBucketAsync` 签名 |

---

## 2. 关键接口签名与数据结构

### 2.1 gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc ListOssObjects(ListOssObjectsRequest) returns (ListOssObjectsResponse);

message ListOssObjectsRequest {
  OssBucket bucket = 1;
}

message ListOssObjectsResponse {
  repeated OssObjectInfo objects = 1;
}

message OssObjectInfo {
  string object_path = 1;
  int64 size = 2;
  int64 last_modified = 3;  // Unix 秒时间戳
}

enum OssBucket {
  OSS_BUCKET_UNSPECIFIED = 0;
  MISTAKES = 1;
  UPLOADS = 2;
  QUESTIONS = 3;
}
```

### 2.2 IOssService 相关方法

```csharp
// Ruoyu.Study.Common/Oss/S3OssService.cs
public enum OssBucket
{
    Mistakes,
    Uploads,
    Questions,
}

public interface IOssService
{
    Task<List<OssObjectInfo>> ListObjectsWithBucketAsync(OssBucket bucket, string? prefix = null);
    // ... 其他方法
}

public class OssObjectInfo
{
    public string ObjectPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTimeOffset? LastModified { get; set; }
}
```

### 2.3 依赖注入链

| 类型 | 来源 |
|------|------|
| `StudentManagementGrpcServiceImpl` | 构造函数注入 `IOssService`、`ILogger<StudentManagementGrpcServiceImpl>` 等 |
| `IOssService` | 由 DI 提供 → 实现为 `S3OssService`（生产）或 `LocalFileOssService`（开发/测试） |

---

## 3. 数据流描述

### 3.1 列出对象

```
[Caller: gRPC Client]
    │
    ▼
StudentManagementGrpcServiceImpl.ListOssObjects(request, context)
    │
    ├─ 1. 将 request.Bucket (Proto OssBucket) 转换为 Common.Oss.OssBucket 枚举
    │
    ├─ 2. 调用 IOssService.ListObjectsWithBucketAsync(bucket)
    │
    ├─ 3. 遍历返回的 OssObjectInfo 列表
    │     ├─ 映射 ObjectPath → object_path
    │     ├─ 映射 Size → size
    │     └─ 映射 LastModified → last_modified (ToUnixTimeSeconds, null → 0)
    │
    └─ 4. 返回 ListOssObjectsResponse
```

---

## 4. 错误处理策略

| 错误场景 | 处理方式 | 返回值 / 异常 |
|----------|----------|----------------|
| `IOssService.ListObjectsWithBucketAsync` 抛出异常 | 冒泡给 gRPC 框架 | 转为 gRPC Internal 错误 |

---

## 5. 依赖的外部模块接口

| 接口 | 提供方 | 本模块用到的方法 |
|------|--------|------------------|
| `Ruoyu.Study.Common.Oss.IOssService` | `Ruoyu.Study.Common.Oss` 包 | `ListObjectsWithBucketAsync` |

---

## 6. 可测试性设计

### 6.1 外部依赖通过接口注入

- `IOssService` 为接口，可被 Moq 完全替代。
- `StudentManagementGrpcServiceImpl` 构造函数公开，测试中可直接注入 mock。

### 6.2 枚举映射可验证

- Proto `OssBucket` 到 `Common.Oss.OssBucket` 的映射通过强制转换 `(OssBucket)request.Bucket`，测试中可验证映射正确性。

### 6.3 禁止的反模式

- 禁止在 gRPC 实现中直接 new `S3OssService`；必须通过构造注入。
- 禁止在 gRPC 方法中做业务逻辑（如过滤、排序）；仅做映射和委托。
