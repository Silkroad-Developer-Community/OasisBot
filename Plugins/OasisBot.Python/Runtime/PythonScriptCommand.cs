using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OasisBot.Python.Manager;
using RSBot.Core;
using RSBot.Core.Components.Scripting;

namespace OasisBot.Python.Runtime
{
    public class PythonScriptCommand : IScriptCommand
    {
        #region Properties

        public string Name => "python";

        public bool IsBusy { get; private set; }

        public Dictionary<string, string> Arguments =>
            new()
            {
                { "Function", "The Python function to execute" },
                { "Args", "The arguments for the Python function" },
            };

        private PythonPluginManager PluginManager => PythonPlugin.Instance?.Manager?.PluginManager;

        #endregion Properties

        #region Methods

        /// <summary>
        ///     Executes this instance.
        /// </summary>
        /// <param name="arguments"></param>
        /// <returns>
        ///     A value indicating if the command has been executed successfully.
        /// </returns>
        public bool Execute(string[] arguments = null)
        {
            if (arguments == null || arguments.Length == 0)
            {
                Log.Warn("[Script] Invalid python command: Function is missing.");

                return false;
            }

            if (PluginManager == null)
            {
                Log.Warn("[Script] Python plugin manager is not initialized.");
                return false;
            }

            if (IsBusy)
                return false;

            try
            {
                IsBusy = true;

                var function = arguments[0];
                var args = arguments.Skip(1).Where(arg => !string.IsNullOrWhiteSpace(arg)).ToArray();

                Log.Notify($"[Script] Executing Python function: {function}");

                return PluginManager.CallScriptFunction(function, args);
            }
            catch (Exception ex)
            {
                Log.Error($"[Script] Error executing Python function: {ex.Message}");
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public void Stop()
        {
            IsBusy = false;
        }

        #endregion Methods
    }
}
