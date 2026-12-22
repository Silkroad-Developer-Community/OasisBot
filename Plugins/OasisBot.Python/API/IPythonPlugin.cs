using OasisBot.Python.Runtime;

namespace OasisBot.Python.API
{
    /// <summary>
    /// Every API module should implement this interface.
    /// </summary>
    public interface IPythonPlugin
    {
        /// <summary>
        /// Unique name of the module.
        /// </summary>
        string ModuleName { get; }

        /// <summary>
        /// Called once when the module is initialized.
        /// </param>
        void Init(PythonContext context);
    }
}
