namespace System.Threading
{
    internal static class NativeMonitor
    {
        internal static void Enter(object obj) {}

        internal static int TryEnter(object obj, int milliseconds) => 0;

        internal static int Exit(object obj) => 0;

        internal static int Wait(object obj) => 0;

        internal static int WaitMilliseconds(object obj, int milliseconds) => 0;

        internal static int Pulse(object obj) => 0;
    }

    public static class Monitor
    {
        public static void Enter(object obj)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            NativeParallel.Publish(obj);
            NativeMonitor.Enter(obj);
        }

        public static bool TryEnter(object obj)
        {
            return TryEnter(obj, 0);
        }

        public static bool TryEnter(object obj, int millisecondsTimeout)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (millisecondsTimeout < -1)
            {
                throw new ArgumentOutOfRangeException("millisecondsTimeout");
            }

            NativeParallel.Publish(obj);
            return NativeMonitor.TryEnter(obj, millisecondsTimeout) != 0;
        }

        public static void Exit(object obj)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (NativeMonitor.Exit(obj) < 0)
            {
                throw new SynchronizationLockException("The current thread does not own the lock.");
            }
        }

        public static bool Wait(object obj)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (NativeMonitor.Wait(obj) < 0)
            {
                throw new SynchronizationLockException("The current thread does not own the lock.");
            }

            return true;
        }

        public static bool Wait(object obj, int millisecondsTimeout)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (millisecondsTimeout < -1)
            {
                throw new ArgumentOutOfRangeException("millisecondsTimeout");
            }

            int result = NativeMonitor.WaitMilliseconds(obj, millisecondsTimeout);
            if (result < 0)
            {
                throw new SynchronizationLockException("The current thread does not own the lock.");
            }

            return result != 0;
        }

        public static void Pulse(object obj)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (NativeMonitor.Pulse(obj) < 0)
            {
                throw new SynchronizationLockException("The current thread does not own the lock.");
            }
        }
    }
}
