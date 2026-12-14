using System.Windows.Threading;
using Moq;
using Shared.Core.Events;
using Shared.Core.Services;
using Test.TestingUtility.TestUtility;

namespace Shared.CoreTest.Events
{
    public class CommandManagerTests
    {
        class TestCommand : IAeUndoCommandCommand
        {
            public bool Fails { get; init; }
            public bool UndoFails { get; init; }
            public string HintText { get; init; } = "test";
            public bool IsMutation => true;
            public void Execute() => ThrowIf(Fails);
            public void Undo() => ThrowIf(UndoFails);
            static void ThrowIf(bool fails)
            {
                if (fails)
                    throw new InvalidOperationException("failed");
            }
        }

        class Step(Action execute, Action? undo = null, string hint = "step") : IAeUndoCommandCommand
        {
            public string HintText => hint;
            public bool IsMutation => true;
            public void Execute() => execute();
            public void Undo() => (undo ?? (() => { }))();
        }

        Mock<IEventHub> _eventHub = null!;
        Mock<IStandardDialogs> _dialogs = null!;
        CommandManager _commands = null!;

        [SetUp]
        public void Setup()
        {
            _eventHub = new();
            _dialogs = new();
            _commands = new CommandManager(_eventHub.Object, MockScopedLogger.Create(), _dialogs.Object);
        }

        void VerifyErrorShown()
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            _dialogs.Verify(x => x.ShowExceptionWindow(It.IsAny<InvalidOperationException>(), It.IsAny<string>()), Times.Once);
        }

        [Test]
        public void ACommandThatFails_IsShown_AndNotKeptForUndo()
        {
            _commands.ExecuteCommand(new TestCommand { HintText = "first" });
            _eventHub.Invocations.Clear();

            _commands.ExecuteCommand(new TestCommand { HintText = "second", Fails = true });

            Assert.That(_commands.GetUndoHint(), Is.EqualTo("first"));
            _eventHub.Verify(x => x.Publish(It.IsAny<CommandStackChangedEvent>()), Times.Never, "nothing changed");
            VerifyErrorShown();
        }

        [Test]
        public void AnUndoThatFails_IsShown()
        {
            _commands.ExecuteCommand(new TestCommand { UndoFails = true });

            _commands.Undo();

            Assert.That(_commands.CanUndo(), Is.False);
            VerifyErrorShown();
        }

        // A step that threw stayed on the undo stack, so undo took back what it had never done: undoing a divide that failed before
        // removing its mesh put a second copy of the mesh in the scene.
        [Test]
        public void AStepThatThrows_IsNotUndone()
        {
            var undone = 0;
            _commands.ExecuteCommand(new Step(() => { }, () => undone++));

            _commands.ExecuteCommand(new Step(() => throw new InvalidOperationException(), () => undone += 100));
            _commands.Undo();

            Assert.That((undone, _commands.CanUndo()), Is.EqualTo((1, false)), "the undo went to the step before it");
        }

        [Test]
        public void AStepThatThrows_LeavesRedoAlone()
        {
            var redone = 0;
            _commands.ExecuteCommand(new Step(() => redone++));
            _commands.Undo();

            _commands.ExecuteCommand(new Step(() => throw new InvalidOperationException()));
            _commands.Redo();

            Assert.That(redone, Is.EqualTo(2), "nothing happened, so the undone step can still come back");
        }

        [Test]
        public void AnUndoThatThrows_CannotBeRedone()
        {
            _commands.ExecuteCommand(new Step(() => { }, () => throw new InvalidOperationException()));

            _commands.Undo();

            Assert.That((_commands.CanUndo(), _commands.CanRedo), Is.EqualTo((false, false)), "redoing over a half-undone step would apply it twice");
        }

        // The viewport's "Command Undone:" line named the step left on top, so undoing a move read "Object Selected".
        [Test]
        public void TheUndoEvent_NamesTheStepUndone()
        {
            _commands.ExecuteCommand(new Step(() => { }, hint: "Object Selected"));
            _commands.ExecuteCommand(new Step(() => { }, hint: "Transform"));

            _commands.Undo();

            _eventHub.Verify(x => x.Publish(It.Is<CommandStackUndoEvent>(e => e.HintText == "Transform")), Times.Once);
            _eventHub.Verify(x => x.Publish(It.IsAny<CommandStackUndoEvent>()), Times.Once);
        }
    }
}
