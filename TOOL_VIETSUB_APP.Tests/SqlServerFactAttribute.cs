using Xunit;

namespace TOOL_VIETSUB_APP.Tests;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!TestDatabase.IsConfigured)
        {
            Skip = TestDatabase.SkipReason;
        }
    }
}
