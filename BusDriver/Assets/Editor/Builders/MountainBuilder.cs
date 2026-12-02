using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Core.Util;
using UnityEngine;

namespace BusDriver.Editor.Builders {
    // The mountains around the rock faces and the tunnel, so they read as solid ground instead of a
    // single sheet (§3.4's Rockface is a 10 m face with nothing behind it). Visual only: no colliders
    // and nothing tagged Containment, so driving, containment and the §3.5 checks are untouched.
    //
    // For each Rockface run: a rock mass rising behind the face top into a ridge, and at each end a
    // flank that curves away from the road and sinks into the ground, so the face never ends in a
    // bare edge. For a TunnelWall run: the same mass over and beside the tunnel, a portal wall above
    // each opening and flanks either side of it. A flank stops short of stops and stub mouths, and the
    // mass narrows where another stretch of road passes behind it. Deterministic (fixed noise and seed).
    public static class MountainBuilder {
        // How far a flank runs along the road, and how far it turns away from it over that length
        const float FlankLength = 40f;
        const float FlankRecede = 45f;
        // Below the deepest ground next to a mountain (the Drop profile's flat is at about −13 m)
        const float Bottom = -16f;
        // The mass's height above the face top at its highest
        const float MassRise = 22f;
        // Rock over the tunnel ceiling at the centreline
        const float TunnelCover = 8f;
        const float StopClearance = 30f;
        const float StubClearance = 15f;
        // Other stretches of road the mass keeps away from
        const float RoadClearance = 20f;
        // Trees closer than this to a face are taken out (their crowns would poke through the rock)
        const float TreeMargin = 2.5f;

        // The mass behind the face top: lateral steps and rise fractions (of the mass's height); the
        // last column drops back down to Bottom, so the mountain is closed from behind too. Behind a
        // rock face it climbs to a ridge; over the tunnel the ridge is the cover and it falls away.
        static readonly float[] Dx = { 3f, 8f, 16f, 28f, 45f, 65f, 90f, 120f };
        static readonly float[] RockRise = { 0.3f, 0.55f, 0.75f, 0.9f, 1f, 0.92f, 0.7f, 0f };
        static readonly float[] TunnelRise = { -0.02f, -0.08f, -0.2f, -0.35f, -0.52f, -0.7f, -0.85f, 0f };
        // Steep bands are rock, the gentler slopes above them ground
        static readonly int[] RockBands = { 0, 0, 1, 1, 1, 1, 1, 1 };
        static readonly int[] TunnelBands = { 0, 1, 1, 1, 1, 1, 1, 1 };

        sealed class Massif {
            public RouteSide Side;
            public bool Tunnel;
            public float From;
            public float To;
            public float FlankBefore;
            public float FlankAfter;
            public float FaceOffset;
            public float FaceHeight;
            public float FaceLean;
            public float Seed;
            // maxLat lookup every LookupStep over [Start, End]
            public float[] MaxLateral;

            public float Start { get { return From - FlankBefore; } }
            public float End { get { return To + FlankAfter; } }
        }

        const float LookupStep = 2f;

        // Builds the side's mountains under sideRoot, takes out the trees they would swallow and adds
        // a few on their slopes. Called by ProfileBuilder once a side's runs are built.
        public static void Build(RouteDefinition route, RoutePath path, RouteSide side, List<ProfileRun> runs,
                                 List<RouteOpening> openings, Transform sideRoot, string meshFolder, ProfileBuildResult result) {
            List<Massif> massifs = Plan(route, path, side, runs, openings);
            if (massifs.Count == 0) {
                return;
            }
            Transform root = BuilderUtil.Group("Mountains", sideRoot).transform;
            string prefix = side == RouteSide.Left ? "L" : "R";
            for (int i = 0; i < massifs.Count; i++) {
                Massif m = massifs[i];
                MaxLateral(route, path, m);
                string name = $"{prefix}_Mountain{i}";
                Transform group = BuilderUtil.Group($"Mountain {m.From:0}–{m.To:0}", root).transform;
                BuildMass(path, route.generation, m, group, meshFolder, name, result);
            }
            FilterTrees(path, side, massifs, result);
            AddTrees(path, route.generation, side, massifs, result);
        }

        // ------------------------------------------------------------------ planning

        static List<Massif> Plan(RouteDefinition route, RoutePath path, RouteSide side, List<ProfileRun> runs, List<RouteOpening> openings) {
            RouteGeneration g = route.generation;
            List<Massif> list = new List<Massif>();
            for (int i = 0; i < runs.Count; i++) {
                ProfileRun run = runs[i];
                if (run.Profile != SideProfile.Rockface && run.Profile != SideProfile.TunnelWall) {
                    continue;
                }
                bool tunnel = run.Profile == SideProfile.TunnelWall;
                Massif m = new Massif {
                    Side = side,
                    Tunnel = tunnel,
                    From = run.From,
                    To = run.To,
                    FaceOffset = tunnel ? g.tunnelWallOffset : g.rockfaceOffset,
                    FaceHeight = tunnel ? g.tunnelCeilingHeight + TunnelCover : g.rockfaceHeight,
                    FaceLean = tunnel ? 0f : g.rockfaceHeight * Mathf.Tan(g.rockfaceLean * Mathf.Deg2Rad),
                    Seed = run.From * 0.37f + (side == RouteSide.Left ? 11.3f : 47.9f),
                };
                m.FlankBefore = FlankRoom(route, path, side, run.From, -1f, i > 0 ? runs[i - 1] : (ProfileRun?)null, openings);
                m.FlankAfter = FlankRoom(route, path, side, run.To, 1f, i < runs.Count - 1 ? runs[i + 1] : (ProfileRun?)null, openings);
                list.Add(m);
            }
            return list;
        }

        // How far a flank may run from a run's end (dir −1 back, +1 ahead) before it meets something
        // it must not cover: a neighbouring run it can't sit on, a stop, a stub, the route's end
        static float FlankRoom(RouteDefinition route, RoutePath path, RouteSide side, float at, float dir, ProfileRun? neighbour, List<RouteOpening> openings) {
            float room = FlankLength;
            if (neighbour.HasValue) {
                SideProfile p = neighbour.Value.Profile;
                if (p != SideProfile.Forest && p != SideProfile.Drop) {
                    return 0f;
                }
                room = Mathf.Min(room, neighbour.Value.To - neighbour.Value.From);
            }
            room = Mathf.Min(room, dir < 0f ? at : path.TotalLength - at);
            foreach (RouteOpening o in openings) {
                float gap = dir < 0f ? at - o.To : o.From - at;
                if (gap > -1f) {
                    room = Mathf.Min(room, Mathf.Max(0f, gap - StubClearance));
                }
            }
            foreach (RouteStub stub in route.stubs) {
                if (stub.side != side) {
                    continue;
                }
                float gap = (dir < 0f ? at - stub.distance : stub.distance - at) - stub.width;
                if (gap > -stub.width) {
                    room = Mathf.Min(room, Mathf.Max(0f, gap - StubClearance));
                }
            }
            if (side == RouteSide.Right) {
                foreach (RouteStop stop in route.stops) {
                    float gap = dir < 0f ? at - stop.distance : stop.distance - at;
                    if (gap > -StopClearance) {
                        room = Mathf.Min(room, Mathf.Max(0f, gap - StopClearance));
                    }
                }
            }
            return room < 4f ? 0f : room;
        }

        // The widest the mass may reach at each distance: short of any other stretch of road behind
        // it, and short of the centre of a curve it sits inside. Smoothed so it narrows gradually.
        static void MaxLateral(RouteDefinition route, RoutePath path, Massif m) {
            int count = Mathf.CeilToInt((m.End - m.Start) / LookupStep) + 1;
            float[] raw = new float[count];
            float sign = RouteStrip.SideSign(m.Side);
            float far = m.FaceOffset + FlankRecede + m.FaceLean + Dx[Dx.Length - 1];
            for (int k = 0; k < count; k++) {
                float d = Mathf.Min(m.Start + k * LookupStep, m.End);
                RoutePose pose = path.Evaluate(d);
                float limit = far;
                RouteSegment segment = route.segments[path.SegmentIndexAt(d)];
                if (segment.kind == SegmentKind.Arc && (segment.angleDeg >= 0f) == (m.Side == RouteSide.Right)) {
                    limit = Mathf.Min(limit, segment.radius * 0.85f);
                }
                for (float l = m.FaceOffset; l <= limit; l += 4f) {
                    Vector3 p = pose.Position + pose.Right * (l * sign);
                    RouteProjection pr = path.Project(p);
                    if (Mathf.Abs(pr.Distance - d) > 30f && Mathf.Abs(pr.Lateral) < RoadClearance) {
                        limit = l - 4f;
                        break;
                    }
                }
                raw[k] = limit;
            }
            // Minimum over ±24 m, so a constraint is felt a little before and after it
            const int window = 12;
            m.MaxLateral = new float[count];
            for (int k = 0; k < count; k++) {
                float v = float.MaxValue;
                for (int j = Mathf.Max(0, k - window); j <= Mathf.Min(count - 1, k + window); j++) {
                    v = Mathf.Min(v, raw[j]);
                }
                m.MaxLateral[k] = v;
            }
        }

        static float LookupMaxLateral(Massif m, float d) {
            float f = Mathf.Clamp((d - m.Start) / LookupStep, 0f, m.MaxLateral.Length - 1);
            int a = Mathf.FloorToInt(f);
            int b = Mathf.Min(a + 1, m.MaxLateral.Length - 1);
            return Mathf.Lerp(m.MaxLateral[a], m.MaxLateral[b], f - a);
        }

        // ------------------------------------------------------------------ the cross-section

        struct Section {
            public float FaceBase;   // lateral of the face's foot
            public float TopX;       // lateral of the face's top edge
            public float TopY;       // its height
            public float Taper;      // 1 on the run, falling to 0 at a flank's far end
            public float Width;      // the mass's lateral scale, 0.3–1
            public float Rise;       // the mass's height above TopY at its highest
        }

        // 0 on the run, rising to 1 at a flank's far end
        static float FlankU(Massif m, float d) {
            if (d < m.From) {
                return m.FlankBefore > 0f ? Mathf.Clamp01((m.From - d) / m.FlankBefore) : 0f;
            }
            if (d > m.To) {
                return m.FlankAfter > 0f ? Mathf.Clamp01((d - m.To) / m.FlankAfter) : 0f;
            }
            return 0f;
        }

        static Section SectionAt(Massif m, float d) {
            float u = FlankU(m, d);
            float taper = 1f - u * u * (3f - 2f * u);
            Section s;
            s.Taper = taper;
            // Along a flank the face leans back, more so beside the tall tunnel portal. Both its foot
            // and its top only ever move away from the road as the flank goes on: a face that
            // turned back toward the road would show its (unrendered) back and open a slit.
            float flankLean = (m.Tunnel ? 12f : 4f) * Mathf.Sin(u * Mathf.PI * 0.5f);
            s.FaceBase = m.FaceOffset + FlankRecede * Mathf.Pow(u, 1.5f);
            s.TopX = s.FaceBase + m.FaceLean * taper + flankLean;
            float faceTop = m.FaceHeight;
            float rise = MassRise * (0.7f + 0.6f * Mathf.PerlinNoise(d * 0.013f + m.Seed, 1.3f));
            if (m.Tunnel) {
                // The ridge runs over the tunnel. Both sides meet at the centreline, so its noise
                // depends on the distance only.
                rise = MassRise * (0.8f + 0.4f * Mathf.PerlinNoise(d * 0.017f + 3.7f, 0.5f));
                faceTop = m.FaceHeight + rise * 0.6f;
            }
            s.TopY = Mathf.Lerp(-1f, faceTop, taper);
            float maxLateral = LookupMaxLateral(m, d);
            s.Width = Mathf.Clamp((maxLateral - s.TopX) / Dx[Dx.Length - 1], 0.3f, 1f);
            s.Rise = rise;
            return s;
        }

        static StripEdge[] MassEdges(Massif m, float d) {
            Section s = SectionAt(m, d);
            StripEdge[] edges = new StripEdge[Dx.Length + 1];
            edges[0] = new StripEdge(s.TopX, s.TopY);
            float[] rise = m.Tunnel ? TunnelRise : RockRise;
            for (int i = 0; i < Dx.Length; i++) {
                bool last = i == Dx.Length - 1;
                // A ragged skyline and slopes: two octaves of per-column noise
                float n = Mathf.PerlinNoise(d * 0.035f + m.Seed + i * 7.1f, i * 3.3f) - 0.5f;
                float n2 = Mathf.PerlinNoise(d * 0.11f + m.Seed * 1.7f + i * 2.9f, i * 5.3f + 9f) - 0.5f;
                float x = s.TopX + Dx[i] * s.Width + (last ? 0f : n * 4f * s.Width);
                float full = s.TopY + rise[i] * s.Rise + (n * 9f + n2 * 3f) * Mathf.Min(1f, Dx[i] / 16f);
                // Along a flank the whole mass sinks below the ground, never flattening into a sheet
                float y = last ? Bottom : Mathf.Lerp(Bottom, full, s.Taper);
                edges[i + 1] = new StripEdge(x, y);
            }
            return edges;
        }

        // The surface height of the mass at a lateral, or NaN outside it
        static float SurfaceAt(Massif m, float d, float lateral) {
            StripEdge[] e = MassEdges(m, d);
            for (int i = 0; i < e.Length - 1; i++) {
                if (lateral >= e[i].Lateral && lateral <= e[i + 1].Lateral) {
                    float t = (lateral - e[i].Lateral) / Mathf.Max(1e-3f, e[i + 1].Lateral - e[i].Lateral);
                    return Mathf.Lerp(e[i].Height, e[i + 1].Height, t);
                }
            }
            return float.NaN;
        }

        // ------------------------------------------------------------------ meshes

        static void BuildMass(RoutePath path, RouteGeneration g, Massif m, Transform group, string meshFolder, string name, ProfileBuildResult result) {
            Material rock = MaterialLibraryBuilder.Get("Rock");
            Material ground = MaterialLibraryBuilder.Get("Ground");

            // The mass, from the face top back over the ridge and down behind it
            Strip(path, g, m.Side, m.Start, m.End, d => MassEdges(m, d), StripFacing.Up, m.Tunnel ? TunnelBands : RockBands,
                new[] { rock, ground }, group, "Mass", meshFolder, name + "_Mass", result, m.From, m.To);

            // The flanks' own faces: the run has its face already (the containment strip)
            if (m.FlankBefore > 0f) {
                Strip(path, g, m.Side, m.Start, m.From, d => FlankFace(m, d), StripFacing.TowardRoad, null,
                    new[] { rock }, group, "Flank Before", meshFolder, name + "_FlankBefore", result);
            }
            if (m.FlankAfter > 0f) {
                Strip(path, g, m.Side, m.To, m.End, d => FlankFace(m, d), StripFacing.TowardRoad, null,
                    new[] { rock }, group, "Flank After", meshFolder, name + "_FlankAfter", result);
            }
            if (m.Tunnel) {
                // Over the tunnel, from the centreline to the wall line; the mass carries on from there
                Strip(path, g, m.Side, m.From, m.To,
                    d => { Section s = SectionAt(m, d); return new[] { new StripEdge(0f, s.TopY), new StripEdge(s.TopX, s.TopY) }; },
                    StripFacing.Up, null, new[] { ground }, group, "Cover", meshFolder, name + "_Cover", result);
                Portal(path, g, m, m.From, -1f, group, meshFolder, name + "_PortalIn", result);
                Portal(path, g, m, m.To, 1f, group, meshFolder, name + "_PortalOut", result);
            }
        }

        // The face's foot is where the run's own face starts (just under the ground), so at the run's
        // end the flank's edge is exactly the run face's edge; below that it drops straight down
        const float FaceFoot = -0.5f;

        static StripEdge[] FlankFace(Massif m, float d) {
            Section s = SectionAt(m, d);
            float foot = Mathf.Min(FaceFoot, s.TopY - 0.5f);
            return new[] { new StripEdge(s.FaceBase, Bottom), new StripEdge(s.FaceBase, foot), new StripEdge(s.TopX, s.TopY) };
        }

        // The wall above a tunnel mouth: a concrete headwall band, then rock up to the cover
        static void Portal(RoutePath path, RouteGeneration g, Massif m, float at, float dir, Transform group,
                           string meshFolder, string name, ProfileBuildResult result) {
            Section s = SectionAt(m, at);
            float headwall = Mathf.Min(g.tunnelCeilingHeight + 1.5f, s.TopY);
            Quad(path, m.Side, at, dir, 0f, s.TopX, g.tunnelCeilingHeight, headwall, MaterialLibraryBuilder.Get("Wall"),
                group, "Headwall " + (dir < 0f ? "In" : "Out"), meshFolder, name + "_Headwall", result);
            if (s.TopY > headwall + 0.05f) {
                Quad(path, m.Side, at, dir, 0f, s.TopX, headwall, s.TopY, MaterialLibraryBuilder.Get("Rock"),
                    group, "Portal " + (dir < 0f ? "In" : "Out"), meshFolder, name, result);
            }
        }

        // A flat quad across the road at one distance, facing along dir (−1 back toward traffic, +1 ahead)
        static void Quad(RoutePath path, RouteSide side, float at, float dir, float lateralA, float lateralB,
                         float bottom, float top, Material material, Transform group, string label,
                         string meshFolder, string name, ProfileBuildResult result) {
            RoutePose pose = path.Evaluate(at);
            float sign = RouteStrip.SideSign(side);
            Vector3 origin = pose.Position;
            Vector3 a = pose.Right * (lateralA * sign);
            Vector3 b = pose.Right * (lateralB * sign);
            Vector3[] vertices = { a + Vector3.up * bottom, b + Vector3.up * bottom, a + Vector3.up * top, b + Vector3.up * top };
            int[] triangles = { 0, 2, 1, 1, 2, 3 };
            Vector3 normal = Vector3.Cross(vertices[2] - vertices[0], vertices[1] - vertices[0]);
            if (Vector3.Dot(normal, pose.Forward * dir) < 0f) {
                triangles = new[] { 0, 1, 2, 1, 3, 2 };
            }
            Mesh mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Mesh saved = Save(mesh, meshFolder, name, result);
            Renderer(group, label, origin, saved, new[] { material });
        }

        static void Strip(RoutePath path, RouteGeneration g, RouteSide side, float from, float to,
                          System.Func<float, StripEdge[]> edges, StripFacing facing, int[] bandSubmesh, Material[] materials,
                          Transform group, string label, string meshFolder, string name, ProfileBuildResult result,
                          params float[] breaks) {
            List<float> rows = RouteStrip.Rows(from, to, g.sampleStep);
            if (rows.Count < 2) {
                return;
            }
            // Extra rows where other pieces have corners, so the shared edges line up exactly
            foreach (float b in breaks) {
                if (b <= from + 0.05f || b >= to - 0.05f) {
                    continue;
                }
                rows.RemoveAll(r => Mathf.Abs(r - b) < 0.05f);
                rows.Add(b);
            }
            rows.Sort();
            Vector3 origin = path.Evaluate(from).Position;
            Mesh mesh = RouteStrip.Build(path, rows, side, edges, origin, facing, g.uvLength, bandSubmesh, name);
            Mesh saved = Save(mesh, meshFolder, name, result);
            Renderer(group, label, origin, saved, materials);
        }

        static Mesh Save(Mesh mesh, string meshFolder, string name, ProfileBuildResult result) {
            Mesh saved = RoadMeshBuilder.Save(mesh, meshFolder, name);
            result.Meshes.Add(saved);
            return saved;
        }

        // Rendered only: no collider, so nothing here can be driven into or block a containment ray
        static void Renderer(Transform parent, string label, Vector3 origin, Mesh mesh, Material[] materials) {
            GameObject go = new GameObject(label);
            go.transform.SetParent(parent, false);
            go.transform.position = origin;
            go.layer = Layers.World;
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }

        // ------------------------------------------------------------------ trees

        static float LateralOf(RoutePath path, RouteSide side, float distance, Vector3 position) {
            RoutePose pose = path.Evaluate(distance);
            return Vector3.Dot(position - pose.Position, pose.Right) * RouteStrip.SideSign(side);
        }

        // Takes out the side's trees that stand in a flank (or close enough to a face to poke through it)
        static void FilterTrees(RoutePath path, RouteSide side, List<Massif> massifs, ProfileBuildResult result) {
            result.Trees.RemoveAll(tree => {
                if (tree.Side != side) {
                    return false;
                }
                foreach (Massif m in massifs) {
                    if (tree.Distance < m.Start - 3f || tree.Distance > m.End + 3f) {
                        continue;
                    }
                    float d = Mathf.Clamp(tree.Distance, m.Start, m.End);
                    float lateral = LateralOf(path, side, tree.Distance, tree.Position);
                    if (lateral > SectionAt(m, d).FaceBase - TreeMargin) {
                        return true;
                    }
                }
                return false;
            });
        }

        // A scatter of trees on the gentler upper slopes, from their own stream so the existing
        // dressing stays exactly where it was
        static void AddTrees(RoutePath path, RouteGeneration g, RouteSide side, List<Massif> massifs, ProfileBuildResult result) {
            System.Random random = new System.Random(g.dressingSeed * 31 + (side == RouteSide.Left ? 1 : 2));
            float sign = RouteStrip.SideSign(side);
            foreach (Massif m in massifs) {
                for (float d = m.Start + 4f; d < m.End - 4f; d += 3.5f) {
                    float along = d + ((float)random.NextDouble() * 2f - 1f) * 3f;
                    float pick = (float)random.NextDouble();
                    float yaw = (float)random.NextDouble() * 360f;
                    float scale = 0.8f + (float)random.NextDouble() * 0.4f;
                    int variant = random.Next(2);
                    Section s = SectionAt(m, along);
                    if (s.Taper < 0.35f) {
                        continue;
                    }
                    // Past the steep rock, short of the far side
                    float lateral = s.TopX + Mathf.Lerp(Dx[1] + 2f, Dx[6], pick) * s.Width;
                    float y = SurfaceAt(m, along, lateral);
                    if (float.IsNaN(y)) {
                        continue;
                    }
                    RoutePose pose = path.Evaluate(along);
                    Vector3 position = pose.Position + pose.Right * (lateral * sign);
                    position.y = pose.Position.y + y - 0.3f;
                    result.Trees.Add(new DressingSpot {
                        Side = side, Distance = along, Position = position, YawDeg = yaw, Scale = scale, Variant = variant,
                    });
                }
            }
        }
    }
}
