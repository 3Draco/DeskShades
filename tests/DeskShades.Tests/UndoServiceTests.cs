using DeskShades.Services;

namespace DeskShades.Tests
{
    public class UndoServiceTests
    {
        private static readonly Task<IReadOnlyList<string>> Ok = Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        private sealed class CountingAction : IUndoableAction
        {
            public int Value;
            public string Name => "Zähler";
            public Task<IReadOnlyList<string>> UndoAsync() { Value--; return Ok; }
            public Task<IReadOnlyList<string>> RedoAsync() { Value++; return Ok; }
        }

        private sealed class FailingAction : IUndoableAction
        {
            public string Name => "Fehler";
            public Task<IReadOnlyList<string>> UndoAsync() => throw new IOException("kaputt");
            public Task<IReadOnlyList<string>> RedoAsync() => Ok;
        }

        /// <summary>Hält Undo an, bis der Test es freigibt (z.B. große Kopie vom NAS).</summary>
        private sealed class SlowAction : IUndoableAction
        {
            public readonly TaskCompletionSource<IReadOnlyList<string>> Release = new();
            public string Name => "Langsam";
            public Task<IReadOnlyList<string>> UndoAsync() => Release.Task;
            public Task<IReadOnlyList<string>> RedoAsync() => Ok;
        }

        [Fact]
        public async Task UndoRedo_RunsActionsInOrder()
        {
            var service = new UndoService();
            var a = new CountingAction { Value = 1 };
            var b = new CountingAction { Value = 1 };
            service.Record(a);
            service.Record(b);

            Assert.Empty((await service.UndoAsync())!);
            Assert.Equal(0, b.Value);
            Assert.Equal(1, a.Value);

            Assert.Empty((await service.RedoAsync())!);
            Assert.Equal(1, b.Value);
            Assert.False(service.CanRedo);
        }

        [Fact]
        public async Task NewAction_ClearsRedo()
        {
            var service = new UndoService();
            service.Record(new CountingAction());
            await service.UndoAsync();
            Assert.True(service.CanRedo);

            service.Record(new CountingAction());
            Assert.False(service.CanRedo);
        }

        [Fact]
        public async Task Empty_ReturnsNull()
        {
            var service = new UndoService();
            Assert.Null(await service.UndoAsync());
            Assert.Null(await service.RedoAsync());
        }

        [Fact]
        public async Task History_IsLimited()
        {
            var service = new UndoService();
            for (int i = 0; i < UndoService.MaxDepth + 5; i++) service.Record(new CountingAction());

            int count = 0;
            while (await service.UndoAsync() != null) count++;
            Assert.Equal(UndoService.MaxDepth, count);
        }

        [Fact]
        public async Task FailingUndo_ReportsAndDropsAction()
        {
            var service = new UndoService();
            service.Record(new FailingAction());

            var problems = await service.UndoAsync();

            Assert.Contains("kaputt", problems!.Single());
            Assert.False(service.CanUndo);
            Assert.False(service.CanRedo);
        }

        [Fact]
        public async Task WhileBusy_FurtherUndoIsIgnored()
        {
            var service = new UndoService();
            var first = new CountingAction { Value = 1 };
            var slow = new SlowAction();
            service.Record(first);
            service.Record(slow);

            var running = service.UndoAsync();
            Assert.True(service.IsBusy);
            Assert.False(service.CanUndo);
            Assert.Null(await service.UndoAsync()); // zweites Strg+Z während der Kopie
            Assert.Equal(1, first.Value);

            slow.Release.SetResult(Array.Empty<string>());
            Assert.Empty((await running)!);
            Assert.False(service.IsBusy);
            Assert.True(service.CanUndo);
        }
    }
}
