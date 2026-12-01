using System;
using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database;

namespace Ruoyu.Study.Student.Domain.Tests;

public class TestDbContextHelper : IDisposable
{
    public StudentDbContext Context { get; }

    public TestDbContextHelper()
    {
        var options = new DbContextOptionsBuilder<StudentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        Context = new StudentDbContext(options);
        Context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        Context.Dispose();
    }
}
