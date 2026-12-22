using System;

namespace OasisBot.Python.Runtime
{
    public class PythonContext
    {
        public PythonContext(PythonManager manager, PythonExecutor executor, Action<string> log)
        {
            Manager = manager;
            Executor = executor;
            Log = log;
        }

        public PythonManager Manager { get; }
        public PythonExecutor Executor { get; }
        public Action<string> Log { get; }
    }
}
