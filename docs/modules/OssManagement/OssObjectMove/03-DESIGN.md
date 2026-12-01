# OssObjectMove — 架构与设计 (DESIGN)

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── docs/modules/OssManagement/OssObjectMove/
│   ├── 01-FEATURE.md
│   ├── 02-SPEC.md
│   ├── 03-DESIGN.md               ← 本文件
│   ├── 04-TASKS.md
│   ├── 05-TESTS.md
│   └── 06-CONVENTIONS.md
│
├── src/
│   └── Service/
│       └── StudentManagementGrpcServiceImpl.cs  # MoveOssObject gRPC 实现
│
└── (IOssService 位于 ruoyu.common 包)
    └── Ruoyu.Study.Common/Oss/S3OssService.cs  # IOssService 接口 + CopyObjectAsync/DeleteAsync
```

### 1.1 文件职责精确到每个文件

| 文件 | 职责 | 不得变更的公共 API |
|------|------|--------------------|
| `StudentManagementGrpcServiceImpl.cs` | gRPC 入口，编排路径计算 → 复制 → 删除流程 | `MoveOssObject` 方法签名 |
| `S3OssService.cs`（ruoyu.common） | `IOssService` 接口定义 + `CopyObjectAsync` / `DeleteAsync` 实现 | `CopyObjectAsync`、`DeleteAsync` 签名 |

---

## 2. 关键接口签名与数据结构

### 2.1 gRPC 接口

```protobuf
// src/Contract/Protos/student.proto
rpc MoveOssObject(MoveOssObjectRequest) returns (MoveOssObjectResponse);

message MoveOssObjectRequest {
  string source_path = 1;
  OssBucket dest_bucket = 2;
}

message MoveOssObjectResponse {
  bool success = 1;
  string error_message = 2;
  string new_path = 3;
}
```

### 2.2 IOssService 相关方法

```csharp
// Ruoyu.Study.Common/Oss/S3OssService.cs
public interface IOssService
{
    Task CopyObjectAsync(string sourcePath, string destPath);
    Task<bool> DeleteAsync(string objectPath);
    // ... 其他方法
}
```

### 2.3 路径转换逻辑

```csharp
// StudentManagementGrpcServiceImpl.cs
var destPrefix = request.DestBucket switch
{
    Contract.Protos.OssBucket.Mistakes => "mistakes",
    Contract.Protos.OssBucket.Questions => "questions",
    _ => "others"
};

string newPath;
if (sourcePath.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
    newPath = destPrefix + sourcePath.Substring(7);  // 替换 "uploads" 前缀
else
    newPath = $"{destPrefix}/{sourcePath}";           // 添加目标桶前缀
```

### 2.4 依赖注入链

| 类型 | 来源 |
|------|------|
| `StudentManagementGrpcServiceImpl` | 构造函数注入 `IOssService`、`ILogger<StudentManagementGrpcServiceImpl>` |
| `IOssService` | 由 DI 提供 → `S3OssService` 或 `LocalFileOssService` (Singleton) |

---

## 3. 数据流描述

### 3.1 移动对象

```
[Caller: gRPC Client]
    │
    ▼
StudentManagementGrpcServiceImpl.MoveOssObject(request, context)
    │
    ├─ 1. 校验 request.SourcePath 非空
    │     └─ 空白 → throw RpcException(InvalidArgument)
    │
    ├─ 2. 校验 request.DestBucket 不为 Unspecified/Uploads
    │     └─ 非法 → throw RpcException(InvalidArgument)
    │
    ├─ 3. 计算目标路径 newPath
    │     ├─ sourcePath.StartsWith("uploads/") → 替换前缀
    │     └─ 否则 → 添加目标桶前缀
    │
    ├─ 4. 复制到目标位置
    │     └─ _ossService.CopyObjectAsync(sourcePath, newPath)
    │     └─ 失败 → throw RpcException(Internal, "Failed to copy object: ...")
    │
    ├─ 5. 删除源文件
    │     └─ _ossService.DeleteAsync(sourcePath)
    │     └─ 失败 → throw RpcException(Internal, "Object copied but failed to delete source: ...")
    │
    └─ 6. 返回 MoveOssObjectResponse { Success=true, NewPath=newPath }
```

---

## 4. 错误处理策略

| 错误场景 | 处理方式 | 返回值 / 异常 |
|----------|----------|----------------|
| `source_path` 为空 | 抛 `RpcException` | `StatusCode.InvalidArgument, "source_path is required"` |
| `dest_bucket` 为 Unspecified/Uploads | 抛 `RpcException` | `StatusCode.InvalidArgument, "dest_bucket must be Mistakes or Questions"` |
| `CopyObjectAsync` 抛出异常 | 捕获并抛 `RpcException` | `StatusCode.Internal, "Failed to copy object: {ex.Message}"` |
| `DeleteAsync` 抛出异常 | 捕获并抛 `RpcException` | `StatusCode.Internal, "Object copied but failed to delete source: {ex.Message}"` |
| `DeleteAsync` 返回 false | 抛出 RpcException(StatusCode.Internal) | `StatusCode.Internal, "Object copied but failed to delete source"` |

---

## 5. 依赖的外部模块接口

| 接口 | 提供方 | 本模块用到的方法 |
|------|--------|------------------|
| `Ruoyu.Study.Common.Oss.IOssService` | `Ruoyu.Study.Common.Oss` 包 | `CopyObjectAsync`, `DeleteAsync` |

---

## 6. 可测试性设计

### 6.1 外部依赖通过接口注入

- `IOssService` 为接口，可被 Moq 完全替代。
- `StudentManagementGrpcServiceImpl` 构造函数公开，测试中可直接注入 mock。

### 6.2 路径转换逻辑可独立验证

- 路径转换逻辑内联在 gRPC 方法中，测试中可通过不同输入验证转换结果。

### 6.3 禁止的反模式

- 禁止在 gRPC 实现中直接 new `S3OssService`；必须通过构造注入。
- 禁止吞掉复制/删除异常；应转为 gRPC 错误返回给调用方。
