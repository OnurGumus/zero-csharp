// Also compiled for .NET (dotnet/), where the rest of the package is Microsoft's.
namespace Microsoft.Extensions.Logging
{
    /// <summary>
    /// For a logger that is done with a message when Log returns, such as one that writes to a file. The memory of a
    /// call is then used again after it. So Log must not keep what it is given, nor an object made while it runs: not the
    /// message, not a new string. That goes for the program's other objects, too. Get the text from the formatter, which
    /// takes care of a ToString() that keeps its text. One that Log calls itself runs in the call's memory, and so does
    /// a formatter that this logger makes to pass a message on: the same goes for both.
    /// BeginScope, too, runs in the memory of its caller. It may keep the state and what it makes until the scope is
    /// disposed, but not longer: make a list of the open scopes in the constructor, not when the first one opens.
    /// On .NET it does nothing: the garbage collector finds out by itself.
    /// </summary>
    public interface IKeepsNothing { }
}
