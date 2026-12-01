# AvailableSubjectList — 设计说明 (DESIGN)

## 本功能在项目中的目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Service/
│   │   └── StudentManagementGrpcServiceImpl.cs      # gRPC 入口 (GetAvailableSubjects)
│   ├── Contract/Protos/
│   │   └── student.proto                            # gRPC 消息定义 (Subject 枚举)
│   └── (无领域服务/仓储依赖)
├── test/
│   └── Services/
│       └── StudentOpenSubjectDomainServiceTests.cs   # 单元测试
└── docs/modules/StudentOpenSubject/AvailableSubjectList/     # 本文档所在目录
    ├── 01-FEATURE.md
    ├── 02-SPEC.md
    ├── 03-DESIGN.md
    ├── 04-TASKS.md
    ├── 05-TESTS.md
    └── 06-CONVENTIONS.md
```

## 关键接口签名和数据结构定义

### gRPC 消息定义

```protobuf
// src/Contract/Protos/student.proto

enum Subject {
  SUBJECT_UNSPECIFIED = 0;
  CHINESE = 1;      // 语文
  MATHEMATICS = 2;  // 数学
  ENGLISH = 3;      // 英语
  PHYSICS = 4;      // 物理
  CHEMISTRY = 5;    // 化学
  BIOLOGY = 6;      // 生物
  HISTORY = 7;      // 历史
  GEOGRAPHY = 8;    // 地理
  POLITICS = 9;     // 政治
}

message SubjectOption {
  int32 value = 1;
  string name = 2;
  string display_name = 3;
}

message AvailableSubjectsResponse {
  repeated SubjectOption subjects = 1;
}
```

### gRPC 服务方法

```csharp
// src/Service/StudentManagementGrpcServiceImpl.cs

public override Task<AvailableSubjectsResponse> GetAvailableSubjects(
    Empty request, ServerCallContext context)
{
    var subjects = new AvailableSubjectsResponse
    {
        Subjects =
        {
            new SubjectOption { Value = 1, Name = "CHINESE", DisplayName = "语文" },
            new SubjectOption { Value = 2, Name = "MATHEMATICS", DisplayName = "数学" },
            new SubjectOption { Value = 3, Name = "ENGLISH", DisplayName = "英语" },
            new SubjectOption { Value = 4, Name = "PHYSICS", DisplayName = "物理" },
            new SubjectOption { Value = 5, Name = "CHEMISTRY", DisplayName = "化学" },
            new SubjectOption { Value = 6, Name = "BIOLOGY", DisplayName = "生物" },
            new SubjectOption { Value = 7, Name = "HISTORY", DisplayName = "历史" },
            new SubjectOption { Value = 8, Name = "GEOGRAPHY", DisplayName = "地理" },
            new SubjectOption { Value = 9, Name = "POLITICS", DisplayName = "政治" }
        }
    };
    return Task.FromResult(subjects);
}
```

### 注入的外部依赖

无。本功能不依赖任何仓储、数据库或外部服务。

## 数据流描述（步骤序列）

### 获取可用科目列表流程 (`GetAvailableSubjects`)

1. 客户端传入 `Empty` 消息。
2. gRPC 服务层直接构造 9 个硬编码的 `SubjectOption` 对象（编号 1–9，含英文名与中文显示名），按编号顺序排列。
3. 使用 `Task.FromResult` 同步返回，无异步操作。

## 错误处理策略

- 本功能无参数校验需求（输入为 `Empty`）。
- 无外部依赖，不存在失败路径。
- 不需要日志记录。

## 依赖的外部模块接口

无外部依赖。

## 可测试性设计

- **无依赖注入**：方法为纯构造逻辑，可直接测试。
- **确定性**：返回值完全确定，无时间、随机数等不确定因素。
- **同步返回**：使用 `Task.FromResult`，测试中可直接 `await` 结果。
