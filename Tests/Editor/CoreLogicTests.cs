using System;
using NUnit.Framework;

namespace VRQuickTest.Tests
{
    internal sealed class CoreLogicTests
    {
        [Test]
        public void StateMachine_AllowsExpectedPipelineSequence()
        {
            var machine = new QuickTestStateMachine();
            machine.TransitionTo(QuickTestState.Validating);
            machine.TransitionTo(QuickTestState.Building);
            machine.TransitionTo(QuickTestState.Installing);
            machine.TransitionTo(QuickTestState.Launching);
            machine.TransitionTo(QuickTestState.Running);
            machine.TransitionTo(QuickTestState.Stopping);
            machine.TransitionTo(QuickTestState.Cleaning);
            machine.TransitionTo(QuickTestState.Idle);

            Assert.That(machine.Current, Is.EqualTo(QuickTestState.Idle));
        }

        [Test]
        public void StateMachine_RejectsInvalidTransition()
        {
            var machine = new QuickTestStateMachine();
            Assert.Throws<InvalidOperationException>(() => machine.TransitionTo(QuickTestState.Running));
        }

        [Test]
        public void RestorableSetting_RestoresOriginalValueAfterExceptionScope()
        {
            var value = "production";
            try
            {
                using (var snapshot = new RestorableSetting<string>(() => value, next => value = next))
                {
                    snapshot.SetTemporary("quicktest");
                    Assert.That(value, Is.EqualTo("quicktest"));
                    throw new ExpectedTestException();
                }
            }
            catch (ExpectedTestException)
            {
                // Expected: verifies restoration on exceptional exit.
            }

            Assert.That(value, Is.EqualTo("production"));
        }

        [Test]
        public void FingerprintsMatchOnlyWhenHashAndSceneMatch()
        {
            var first = new BuildFingerprint { Hash = "abc", ScenePath = "Assets/A.unity" };
            var same = new BuildFingerprint { Hash = "abc", ScenePath = "Assets/A.unity" };
            var changedScene = new BuildFingerprint { Hash = "abc", ScenePath = "Assets/B.unity" };
            var changedHash = new BuildFingerprint { Hash = "def", ScenePath = "Assets/A.unity" };

            Assert.That(first.Matches(same), Is.True);
            Assert.That(first.Matches(changedScene), Is.False);
            Assert.That(first.Matches(changedHash), Is.False);
            Assert.That(first.Matches(null), Is.False);
        }

        [TestCase("plain", "plain")]
        [TestCase("two words", "\"two words\"")]
        [TestCase("", "\"\"")]
        public void ProcessArgumentsAreQuotedWithoutShellExpansion(string input, string expected)
        {
            Assert.That(ProcessRunner.QuoteProcessArgument(input), Is.EqualTo(expected));
        }

        private sealed class ExpectedTestException : Exception
        {
        }
    }
}
