using System;
using OasisBot.Python.Runtime;
using Python.Runtime;
using RSBot.Core;
using RSBot.Core.Objects;

namespace OasisBot.Python.API.Core
{
    public class NavigationAPI : IPythonPlugin
    {
        public string ModuleName => "navigation";

        public void Init(PythonContext context) { }

        public PyList get_navlink_path(float x, float y, ushort region)
        {
            using (Py.GIL())
            {
                var result = new PyList();
                if (!NavigationMover.TryGetPath(x, y, region, out var path))
                    return result;

                foreach (var step in path)
                {
                    if (step == null)
                        continue;
                    result.Append(
                        PythonData.Dict(
                            ("type", step.Edge?.Type ?? "walk"),
                            ("x", step.Position.X),
                            ("y", step.Position.Y),
                            ("z", step.Position.ZOffset),
                            ("region", step.Position.Region.Id),
                            ("npc", step.Edge?.Npc ?? string.Empty),
                            ("dest", step.Edge?.Dest ?? 0)
                        )
                    );
                }
                return result;
            }
        }

        public bool move_to_navlink(float x, float y, ushort region)
        {
            return NavigationMover.StartMove(x, y, region, out var error);
        }

        public bool move_with_navlink(float x, float y, ushort region)
        {
            return move_to_navlink(x, y, region);
        }

        public bool stop_navlink_move()
        {
            NavigationMover.Stop();
            return true;
        }

        public bool is_navlink_moving()
        {
            return NavigationMover.IsMoving;
        }
    }
}
