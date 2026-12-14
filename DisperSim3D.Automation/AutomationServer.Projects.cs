using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DisperSim3D.Core;
using DisperSim3D.Geometry;
using DisperSim3D.Models;

namespace DisperSim3D.Automation
{
    /// <summary>
    /// A project made in one call for another program (DWSIM's process safety study sends its release this way), and
    /// what such a program reads back from a run: how far each level of a stored field reaches, and an isosurface as OBJ.
    /// </summary>
    internal sealed partial class AutomationServer
    {
        /// <summary>
        /// POST /project/new: {"path": "...xml", "name", "domainSizeM", "gas": {...}, "meteo": {...}, "decorations": [{"path", "name", "obstacle"}]}.
        /// Writes a new project with the gas in its library, the weather as a uniform wind field and the geometry as
        /// decorations, and opens it.
        /// </summary>
        private async Task<Response> NewProjectAsync(Request r)
        {
            JsonObject body = ReadJson(r);
            string path = RequiredString(body, "path");
            if (!path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                throw new HttpError(400, "A new project is written as .xml.");
            var scene = new Scene3D { Name = OptionalString(body, "name") ?? Path.GetFileNameWithoutExtension(path) };
            double domain = OptionalDouble(body, "domainSizeM") ?? 200;
            scene.GeneralSettings.DefaultDomainSizeM = domain;

            if (body["gas"] is JsonObject g)
            {
                var gas = new GasProperties
                {
                    Name = OptionalString(g, "name") ?? "Gas",
                    MolarMass = OptionalDouble(g, "molarMassKgMol") ?? 0.029,
                    SpecificHeatJPerKgK = OptionalDouble(g, "specificHeatJPerKgK") ?? 0,
                    LFL = OptionalDouble(g, "lflKgM3") ?? 0,
                    UFL = OptionalDouble(g, "uflKgM3") ?? 0,
                    IDLH = OptionalDouble(g, "idlhKgM3") ?? 0,
                    HeatOfCombustionJPerKg = OptionalDouble(g, "heatOfCombustionJPerKg") ?? 0,
                    IsCryogenic = g["cryogenic"] is JsonValue c && c.TryGetValue(out bool cryo) && cryo
                };
                scene.GasLibrary.Add(new GasLibraryItem { Id = Guid.NewGuid().ToString(), Name = gas.Name, Kind = GasLibraryItemKind.Pure, PureGas = gas, IsCryogenic = gas.IsCryogenic });
            }

            var meteo = new MeteorologicalConditions();
            if (body["meteo"] is JsonObject m)
            {
                meteo.WindSpeed = OptionalDouble(m, "windSpeed") ?? meteo.WindSpeed;
                meteo.WindDirectionDeg = OptionalDouble(m, "windDirectionDeg") ?? meteo.WindDirectionDeg;
                string? stab = OptionalString(m, "stability");
                if (stab != null && Enum.TryParse(stab.Trim().Substring(0, 1), true, out PasquillStabilityClass cls)) meteo.StabilityClass = cls;
                meteo.AmbientTemperature = OptionalDouble(m, "ambientTemperatureK") ?? meteo.AmbientTemperature;
                meteo.AmbientPressure = OptionalDouble(m, "ambientPressurePa") ?? meteo.AmbientPressure;
                meteo.RelativeHumidity = OptionalDouble(m, "relativeHumidity") ?? meteo.RelativeHumidity;
                meteo.RoughnessLengthM = OptionalDouble(m, "roughnessLengthM") ?? meteo.RoughnessLengthM;
                meteo.WindMeasurementHeightM = OptionalDouble(m, "windMeasurementHeightM") ?? meteo.WindMeasurementHeightM;
            }
            scene.WindFieldScenarios.Add(new WindFieldScenario
            {
                Id = Guid.NewGuid().ToString(),
                Name = OptionalString(body, "windName") ?? "Weather",
                Meteo = meteo,
                DomainSizeM = domain,
                GridResolution = scene.GeneralSettings.DefaultGridResolution
            });

            if (body["decorations"] is JsonArray decos)
                foreach (var node in decos)
                {
                    if (node is not JsonObject d) continue;
                    string file = RequiredString(d, "path");
                    if (!File.Exists(file)) throw new HttpError(400, "The geometry file " + file + " is not there.");
                    var deco = new Decoration3D
                    {
                        Name = OptionalString(d, "name") ?? Path.GetFileNameWithoutExtension(file),
                        FilePath = file,
                        Position = new Point3D(0, 0, 0),
                        Rotation = new Vector3D(0, 0, 0),
                        Scale = 1.0,
                        IsObstacle = !(d["obstacle"] is JsonValue o && o.TryGetValue(out bool obstacle) && !obstacle)
                    };
                    scene.Decorations.Add(deco);
                }

            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            SceneFileSaver.Save(scene, path);
            await _host.OpenProjectAsync(path);
            _log.Add("new project " + path);
            return JsonResponse(200, new { ok = true, path, gases = scene.GasLibrary.Count, decorations = scene.Decorations.Count });
        }

        /// <summary>The result channel by its suffix or its name ("" or "Species" for the gas).</summary>
        private static ResultChannel FindChannel(string? key)
        {
            key ??= "";
            foreach (var c in ResultChannels.All)
                if (string.Equals(c.Suffix, key, StringComparison.OrdinalIgnoreCase) || string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase))
                    return c;
            throw new HttpError(400, "No result channel " + key + "; one of " + string.Join(", ", ResultChannels.All.Select(c => c.Name)) + ".");
        }

        private async Task<(Scene3D, Simulation)> SceneAndSimulationAsync(string key)
        {
            Simulation? sim = null;
            Scene3D? scene = null;
            await _host.RunOnUiThreadAsync(() =>
            {
                scene = _host.CurrentScene;
                if (scene != null) sim = FindSimulation(scene, key);
                return Task.CompletedTask;
            });
            if (scene == null) throw new HttpError(409, "No project is open.");
            if (sim == null) throw new HttpError(404, "No simulation " + key + " in the project.");
            return (scene, sim);
        }

        /// <summary>
        /// GET /simulations/levels?id=&amp;channel=&amp;levels=a,b&amp;x=&amp;y=: for each level, the farthest horizontal
        /// distance from (x, y) (the source when left out) of a cell whose peak over time reaches it, and how many cells do.
        /// </summary>
        private async Task<Response> SimulationLevelsAsync(Request r)
        {
            if (!r.Query.TryGetValue("id", out string? key) || string.IsNullOrWhiteSpace(key))
                throw new HttpError(400, "Give the simulation as ?id=.");
            r.Query.TryGetValue("channel", out string? channelKey);
            var channel = FindChannel(channelKey);
            if (!r.Query.TryGetValue("levels", out string? text) || string.IsNullOrWhiteSpace(text))
                throw new HttpError(400, "Give the levels as ?levels=a,b,c.");
            var levels = text.Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToList();
            var (scene, sim) = await SceneAndSimulationAsync(key);
            var source = scene.TopLevelSources.FirstOrDefault(s => s.Id == sim.SourceId);
            double x0 = r.Query.TryGetValue("x", out string? xs) ? double.Parse(xs, CultureInfo.InvariantCulture) : source?.Position.X ?? 0;
            double y0 = r.Query.TryGetValue("y", out string? ys) ? double.Parse(ys, CultureInfo.InvariantCulture) : source?.Position.Y ?? 0;

            var result = StoredFields.Load(sim, channel) ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            // the worst over time: the peak, or the lowest for a channel whose low value is the hazard (oxygen, visibility)
            var peak = StoredFields.Collapse(result, channel, ViewTimeMode.PeakOverTime)
                ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            int nx = peak.GetLength(0), ny = peak.GetLength(1), nz = peak.GetLength(2);
            double half = StoredFields.Half(sim);
            double cell = 2.0 * half / nx;
            double ox = sim.SnapshotDomainCenterX - half, oy = sim.SnapshotDomainCenterY - half;
            var rows = new List<object>();
            double max = double.MinValue;
            foreach (double v in peak) max = Math.Max(max, v);
            foreach (double level in levels)
            {
                double reach = 0;
                int count = 0;
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < ny; j++)
                        for (int k = 0; k < nz; k++)
                        {
                            double v = peak[i, j, k];
                            if (channel.LowIsHazard ? v > level : v < level) continue;
                            count++;
                            double dx = ox + i * cell - x0, dy = oy + j * cell - y0;
                            reach = Math.Max(reach, Math.Sqrt(dx * dx + dy * dy));
                        }
                rows.Add(new { level, reachM = reach, cells = count, cellVolumeM3 = cell * cell * cell });
            }
            return JsonResponse(200, new
            {
                id = sim.Id,
                channel = channel.Name,
                unit = channel.Suffix == "" ? (FieldTransform.StoresSpeciesAsKgPerM3(sim) ? "kg/m³" : "mass fraction") : channel.Unit,
                cellM = cell,
                grid = new[] { nx, ny, nz },
                peakMax = max,
                levels = rows
            });
        }

        /// <summary>
        /// POST /simulations/isosurface: {"id", "channel", "level", "path"}: writes the isosurface of the peak over time at
        /// the level as a Wavefront OBJ in the project's frame (metres, z up).
        /// </summary>
        private async Task<Response> SimulationIsosurfaceAsync(Request r)
        {
            JsonObject body = ReadJson(r);
            string key = RequiredString(body, "id");
            string path = RequiredString(body, "path");
            double level = OptionalDouble(body, "level") ?? throw new HttpError(400, "Give the level.");
            var channel = FindChannel(OptionalString(body, "channel"));
            var (_, sim) = await SceneAndSimulationAsync(key);
            var result = StoredFields.Load(sim, channel) ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            var peak = StoredFields.Collapse(result, channel, ViewTimeMode.PeakOverTime)
                ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            double half = StoredFields.Half(sim);
            double cell = 2.0 * half / peak.GetLength(0);
            var iso = PortableMarchingCubes.GenerateIsosurface(peak, level, sim.SnapshotDomainCenterX - half, sim.SnapshotDomainCenterY - half, 0, cell, cell, cell);
            var sb = new StringBuilder();
            sb.Append("# DisperSim 3D: ").Append(sim.Name).Append(", ").Append(channel.Name).Append(" at ").Append(level.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            int triangles = 0;
            if (iso.HasValue)
            {
                var mesh = iso.Value;
                for (int i = 0; i < mesh.VertexCount; i++)
                    sb.Append("v ").Append(mesh.Positions[3 * i].ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                      .Append(mesh.Positions[3 * i + 1].ToString("R", CultureInfo.InvariantCulture)).Append(' ')
                      .Append(mesh.Positions[3 * i + 2].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                for (int t = 0; t < mesh.TriangleCount; t++)
                    sb.Append("f ").Append(mesh.Indices[3 * t] + 1).Append(' ').Append(mesh.Indices[3 * t + 1] + 1).Append(' ').Append(mesh.Indices[3 * t + 2] + 1).Append('\n');
                triangles = mesh.TriangleCount;
            }
            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, sb.ToString());
            return JsonResponse(200, new { ok = true, path, triangles });
        }

        /// <summary>
        /// POST /simulations/field: {"id", "channel", "path"}: writes the peak over time of a stored field as a ".dsfield"
        /// file, little-endian: "DSF1", int32 nx, ny, nz, float64 x0, y0, z0 (the grid's corner, as the isosurfaces take it)
        /// and the cubic cell size, a UTF-8 unit string (int32 length, bytes), then nx·ny·nz float32 values with i fastest,
        /// then j, then k.
        /// </summary>
        private async Task<Response> SimulationFieldAsync(Request r)
        {
            JsonObject body = ReadJson(r);
            string key = RequiredString(body, "id");
            string path = RequiredString(body, "path");
            var channel = FindChannel(OptionalString(body, "channel"));
            var (_, sim) = await SceneAndSimulationAsync(key);
            var result = StoredFields.Load(sim, channel) ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            var peak = StoredFields.Collapse(result, channel, ViewTimeMode.PeakOverTime)
                ?? throw new HttpError(404, "The simulation did not store " + channel.Name + ".");
            int nx = peak.GetLength(0), ny = peak.GetLength(1), nz = peak.GetLength(2);
            double half = StoredFields.Half(sim);
            double cell = 2.0 * half / nx;
            string unit = channel.Suffix == "" ? (FieldTransform.StoresSpeciesAsKgPerM3(sim) ? "kg/m³" : "mass fraction") : channel.Unit;
            string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(Encoding.ASCII.GetBytes("DSF1"));
                w.Write(nx); w.Write(ny); w.Write(nz);
                w.Write(sim.SnapshotDomainCenterX - half); w.Write(sim.SnapshotDomainCenterY - half); w.Write(0.0); w.Write(cell);
                byte[] u = Encoding.UTF8.GetBytes(unit);
                w.Write(u.Length); w.Write(u);
                for (int k = 0; k < nz; k++)
                    for (int j = 0; j < ny; j++)
                        for (int i = 0; i < nx; i++)
                            w.Write((float)peak[i, j, k]);
            }
            return JsonResponse(200, new { ok = true, path, grid = new[] { nx, ny, nz }, cellM = cell, unit });
        }
    }
}
