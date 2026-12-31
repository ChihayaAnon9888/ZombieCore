using System;
using Unity.Jobs;

namespace ZombieCore
{
    // Several processor cores for what can be done at once: the same small piece of work for thousands who do not touch each other. It goes to the threads the
    // engine has anyway for its own work, one for each core, and the thread that runs the game works along. Threads of our own would fight with those for the
    // cores, and the whole frame would wait for the one that has just lost.
    internal sealed class Team
    {
        public bool Off;
        public const int Parts = 6;

        private struct Piece : IJobParallelFor
        {
            public int count;
            public void Execute(int p) => work(p, count * p / Parts, count * (p + 1) / Parts);
        }

        private static Action<int, int, int> work;                        // which part, from, to

        // Comes back when all of it is done.
        public void Do(int n, Action<int, int, int> what)
        {
            if (Off || n < 400)
            {
                what(0, 0, n);
                return;
            }
            work = what;
            try { new Piece { count = n }.Schedule(Parts, 1).Complete(); }
            finally { work = null; }
        }
    }
}
