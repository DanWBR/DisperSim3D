using System.Collections.Concurrent;
using DisperSim3D.Core;
using DisperSim3D.Extensibility;
using DisperSim3D.Geometry;
using DisperSim3D.Models;

namespace DisperSim3D.Automation
{
    /// <summary>
    /// The project's wind fields: where each one stands, and the OpenFOAM run (simpleFoam) that computes one, as
    /// its Run command in the project tree does. The built-in dispersion solvers run only on a wind field that is Ready.
    /// </summary>
    internal sealed partial class AutomationServer
    {
        /// <summary>The progress of the wind field runs started here, by wind field id: the fraction and the last message.</summary>
        private readonly ConcurrentDictionary<string, (double Fraction, string Message)> _windProgress = new();

        private static object WindFieldJson(WindFieldScenario w, (double Fraction, string Message)? progress) => new
        {
            w.Id,
            w.Name,
            status = w.Status.ToString(),
            w.StatusMessage,
            w.DomainSizeM,
            w.GridResolution,
            w.UseFluidX3D,
            progress = progress?.Fraction,
            lastMessage = progress?.Message
        };

        private static WindFieldScenario? FindWindField(Scene3D scene, string? key) =>
            string.IsNullOrWhiteSpace(key)
                ? scene.WindFieldScenarios.FirstOrDefault()
                : scene.WindFieldScenarios.FirstOrDefault(w => w.Id == key)
                  ?? scene.WindFieldScenarios.FirstOrDefault(w => string.Equals(w.Name, key, StringComparison.OrdinalIgnoreCase));

        /// <summary>GET /windfields: the project's wind fields and where each one stands.</summary>
        private async Task<Response> WindFieldsAsync()
        {
            var list = new List<object>();
            Scene3D? scene = null;
            await _host.RunOnUiThreadAsync(() =>
            {
                scene = _host.CurrentScene;
                if (scene != null)
                    foreach (var w in scene.WindFieldScenarios)
                        list.Add(WindFieldJson(w, _windProgress.TryGetValue(w.Id, out var p) ? p : null));
                return Task.CompletedTask;
            });
            if (scene == null) throw new HttpError(409, "No project is open.");
            return JsonResponse(200, new { windFields = list });
        }

        /// <summary>
        /// POST /windfields/run {"windField": "..."} (its id or name; the first one when left out): computes the wind field
        /// with OpenFOAM in the background, around the project's geometry, and answers at once. GET /windfields says when it
        /// is Ready or Failed.
        /// </summary>
        private async Task<Response> RunWindFieldAsync(Request r)
        {
            var body = ReadJson(r);
            string? key = OptionalString(body, "windField");
            WindFieldScenario? wind = null;
            Scene3D? scene = null;
            var obstacles = new List<BoundingBox>();
            bool alreadyRunning = false;
            await _host.RunOnUiThreadAsync(() =>
            {
                scene = _host.CurrentScene;
                if (scene == null) return Task.CompletedTask;
                wind = FindWindField(scene, key);
                if (wind == null || wind.UseFluidX3D) return Task.CompletedTask;
                if (wind.Status == WindFieldStatus.Running) { alreadyRunning = true; return Task.CompletedTask; }
                // as the Run command of the project tree: every piece of geometry with a box blocks the wind
                foreach (var deco in scene.Decorations)
                    if (deco.BoundingBox != null) obstacles.Add(deco.BoundingBox);
                wind.CfdConfig = AppSettings.Instance.CreateCfdConfig();
                wind.Status = WindFieldStatus.Running;
                wind.StatusMessage = "Starting...";
                return Task.CompletedTask;
            });
            if (scene == null) throw new HttpError(409, "No project is open.");
            if (wind == null) throw new HttpError(404, "No wind field " + key + " in the project.");
            if (wind.UseFluidX3D) throw new HttpError(400, "The wind field " + wind.Name + " runs on FluidX3D; run it from the project tree.");
            if (alreadyRunning)
                throw new HttpError(409, "The wind field " + wind.Name + " is already running.");

            var target = wind;
            _windProgress[target.Id] = (0, "Starting...");
            _log.Add("run wind field " + target.Name);
            _ = Task.Run(() =>
            {
                try
                {
                    new WindFieldRunner(new OpenFoamEnvironment()).Run(target, obstacles, (fraction, message) => _windProgress[target.Id] = (fraction, message ?? ""));
                }
                catch (Exception ex)
                {
                    target.Status = WindFieldStatus.Failed;
                    target.StatusMessage = ex.Message;
                }
                _windProgress[target.Id] = (target.Status == WindFieldStatus.Ready ? 1 : _windProgress.TryGetValue(target.Id, out var p) ? p.Fraction : 0, target.StatusMessage ?? "");
                _log.Add("wind field " + target.Name + ": " + target.Status + " " + target.StatusMessage);
                if (_host is IExtenderHost3 h3)
                    _ = _host.RunOnUiThreadAsync(() => { h3.RefreshProject(); return Task.CompletedTask; });
            });
            return JsonResponse(200, new { ok = true, windField = WindFieldJson(target, _windProgress[target.Id]) });
        }
    }
}
