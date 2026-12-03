using System.Reflection;
using Xunit.v3;

namespace Respawn.Testing;

/// <summary>Gives each test class a database of its own, so that the classes of a project run side by
/// side while the tests of one class, which empty its tables, run one after the other (xUnit's default).
/// A test project declares it once: <c>[assembly: DatabasePerClass]</c>.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class DatabasePerClassAttribute : BeforeAfterTestAttribute
{
    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => TestDatabase.Enter(test.TestMethod.TestClass.Class);

    public override void After(MethodInfo methodUnderTest, IXunitTest test) => TestDatabase.Leave();
}
