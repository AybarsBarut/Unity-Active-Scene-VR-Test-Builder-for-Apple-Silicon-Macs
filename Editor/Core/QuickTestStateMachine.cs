using System;
using System.Collections.Generic;

namespace VRQuickTest
{
    internal sealed class QuickTestStateMachine
    {
        private static readonly IReadOnlyDictionary<QuickTestState, HashSet<QuickTestState>> AllowedTransitions =
            new Dictionary<QuickTestState, HashSet<QuickTestState>>
            {
                { QuickTestState.Idle, Set(QuickTestState.Validating, QuickTestState.Installing, QuickTestState.Launching, QuickTestState.Stopping, QuickTestState.Cleaning, QuickTestState.Failed) },
                { QuickTestState.Validating, Set(QuickTestState.Building, QuickTestState.Installing, QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Building, Set(QuickTestState.Installing, QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Installing, Set(QuickTestState.Launching, QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Launching, Set(QuickTestState.Running, QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Running, Set(QuickTestState.Stopping, QuickTestState.Launching, QuickTestState.Cleaning, QuickTestState.Failed) },
                { QuickTestState.Stopping, Set(QuickTestState.Cleaning, QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Cleaning, Set(QuickTestState.Idle, QuickTestState.Failed) },
                { QuickTestState.Failed, Set(QuickTestState.Idle, QuickTestState.Validating, QuickTestState.Installing, QuickTestState.Launching, QuickTestState.Stopping, QuickTestState.Cleaning) }
            };

        public QuickTestState Current { get; private set; } = QuickTestState.Idle;

        public event Action<QuickTestState> Changed;

        public bool IsBusy => Current == QuickTestState.Validating ||
                              Current == QuickTestState.Building ||
                              Current == QuickTestState.Installing ||
                              Current == QuickTestState.Launching ||
                              Current == QuickTestState.Stopping ||
                              Current == QuickTestState.Cleaning;

        public bool CanTransitionTo(QuickTestState next)
        {
            return next == Current || (AllowedTransitions.TryGetValue(Current, out var allowed) && allowed.Contains(next));
        }

        public void TransitionTo(QuickTestState next)
        {
            if (next == Current)
            {
                return;
            }

            if (!CanTransitionTo(next))
            {
                throw new InvalidOperationException($"Invalid VR QuickTest state transition: {Current} -> {next}.");
            }

            Current = next;
            Changed?.Invoke(Current);
        }

        public void Reset()
        {
            if (Current != QuickTestState.Idle)
            {
                Current = QuickTestState.Idle;
                Changed?.Invoke(Current);
            }
        }

        private static HashSet<QuickTestState> Set(params QuickTestState[] states)
        {
            return new HashSet<QuickTestState>(states);
        }
    }
}
