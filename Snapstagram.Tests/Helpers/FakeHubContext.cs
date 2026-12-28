using Microsoft.AspNetCore.SignalR;

namespace Snapstagram.Tests.Helpers;

public sealed record SignalRInvocation(string GroupName, string Method, object?[] Args);

public sealed class FakeHubContext<THub> : IHubContext<THub> where THub : Hub
{
    private readonly FakeHubClients _clients;

    public FakeHubContext(Exception? exceptionToThrow = null)
    {
        _clients = new FakeHubClients(exceptionToThrow);
    }

    public List<SignalRInvocation> Invocations => _clients.Invocations;

    public IHubClients Clients => _clients;

    public IGroupManager Groups => throw new NotImplementedException();

    private sealed class FakeHubClients : IHubClients
    {
        private readonly Exception? _exceptionToThrow;

        public FakeHubClients(Exception? exceptionToThrow)
        {
            _exceptionToThrow = exceptionToThrow;
        }

        public List<SignalRInvocation> Invocations { get; } = [];

        public IClientProxy All => new FakeClientProxy("all", Invocations, _exceptionToThrow);
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => All;
        public IClientProxy Client(string connectionId) => new FakeClientProxy($"client:{connectionId}", Invocations, _exceptionToThrow);
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => All;
        public IClientProxy Group(string groupName) => new FakeClientProxy(groupName, Invocations, _exceptionToThrow);
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => Group(groupName);
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => All;
        public IClientProxy User(string userId) => new FakeClientProxy($"user:{userId}", Invocations, _exceptionToThrow);
        public IClientProxy Users(IReadOnlyList<string> userIds) => All;
    }

    private sealed class FakeClientProxy : IClientProxy
    {
        private readonly string _target;
        private readonly List<SignalRInvocation> _invocations;
        private readonly Exception? _exceptionToThrow;

        public FakeClientProxy(string target, List<SignalRInvocation> invocations, Exception? exceptionToThrow)
        {
            _target = target;
            _invocations = invocations;
            _exceptionToThrow = exceptionToThrow;
        }

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            if (_exceptionToThrow is not null)
            {
                throw _exceptionToThrow;
            }

            _invocations.Add(new SignalRInvocation(_target, method, args));
            return Task.CompletedTask;
        }
    }
}
