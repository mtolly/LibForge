using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using static LibForge.Mesh.HxMesh;

namespace LibForge.Mesh
{
  public class HxMeshConverter
  {
    // These are both very basic converters, it mostly works for non-character models, but character models have much more data that this ignores atm
    public static string ToObj(HxMesh mesh)
    {
      var sb = new StringBuilder();
      foreach (var p in mesh.Points)
      {
        // LX: use InvariantCulture cause .obj always uses '.' as the decimal separator
        sb.AppendLine($"v {p.X.ToString("R", CultureInfo.InvariantCulture)} {p.Y.ToString("R", CultureInfo.InvariantCulture)} {p.Z.ToString("R", CultureInfo.InvariantCulture)}");
      }
      foreach (var p in mesh.Points)
      {
        sb.AppendLine($"vt {p.U1.ToString("R", CultureInfo.InvariantCulture)} {(1 - p.V1).ToString("R", CultureInfo.InvariantCulture)}");
      }
      foreach (var t in mesh.Triangles)
      {
        // Writes vert/uv
        sb.AppendLine($"f {t.V1 + 1}/{t.V1 + 1} {t.V2 + 1}/{t.V2 + 1} {t.V3 + 1}/{t.V3 + 1}");
      }
      return sb.ToString();
    }
    public static HxMesh FromObj(string objText)
    {
      var positions = new List<float[]>();
      var texCoords = new List<float[]>();
      var cornerRefs = new List<int[]>();
      var triRefs = new List<int[]>();

      if (!string.IsNullOrWhiteSpace(objText))
      {
        foreach (var rawLine in objText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
          var line = rawLine.Trim();
          if (line.Length == 0 || line[0] == '#') continue;

          var t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
          if (t.Length < 2) continue;

          switch (t[0])
          {
            case "v":
              if (t.Length >= 4)
                positions.Add([float.Parse(t[1], CultureInfo.InvariantCulture), float.Parse(t[2], CultureInfo.InvariantCulture), float.Parse(t[3], CultureInfo.InvariantCulture)]);
              break;

            case "vt":
              if (t.Length >= 3)
                texCoords.Add([float.Parse(t[1], CultureInfo.InvariantCulture), 1.0f - float.Parse(t[2], CultureInfo.InvariantCulture)]);
              break;

            case "f":
              {
                var start = cornerRefs.Count;
                for (int i = 1; i < t.Length; i++)
                {
                  var parts = t[i].Split('/');

                  int p = FaceIndex(parts[0], positions.Count);
                  int uv = (parts.Length > 1 && parts[1].Length > 0)
                           ? FaceIndex(parts[1], texCoords.Count)
                           : p;

                  cornerRefs.Add([p, uv]);
                }

                for (int i = 2; i < cornerRefs.Count - start; i++)
                  triRefs.Add([start, start + i - 1, start + i]);
                break;
              }
          }
        }
      }

      var points = new List<Point>();
      var lookup = new Dictionary<long, int>();

      int PointIndexFor(int[] corner)
      {
        long key = ((long)corner[0] << 32) | (uint)(corner[1] + 1);
        if (lookup.TryGetValue(key, out int existing)) return existing;

        var pos = positions[corner[0]];
        float u = 0f, v = 0f;
        if (corner[1] >= 0 && corner[1] < texCoords.Count)
        {
          u = texCoords[corner[1]][0];
          v = texCoords[corner[1]][1];
        }

        lookup[key] = points.Count;
        points.Add(new Point
        {
          X = pos[0],
          Y = pos[1],
          Z = pos[2],
          U1 = u,
          V1 = v,
          U2 = u,
          V2 = v
        });
        return lookup[key];
      }

      var triangles = new List<Triangle>(triRefs.Count);
      foreach (var tri in triRefs)
      {
        triangles.Add(new Triangle
        {
          V1 = PointIndexFor(cornerRefs[tri[0]]),
          V2 = PointIndexFor(cornerRefs[tri[1]]),
          V3 = PointIndexFor(cornerRefs[tri[2]])
        });
      }

      return new HxMesh
      {
        Points = points.ToArray(),
        Triangles = triangles.ToArray(),
        Unknown1 = 0,
        Unknown2 = 0,
        Unknown3 = 0,
        Unknown4 = 0
      };
    }

    private static int FaceIndex(string token, int count)
    {
      if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
        return 0;
      return i > 0 ? i - 1 : count + i;
    }   
  }
}
