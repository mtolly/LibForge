using LibForge.Util;
using LibForge.Extensions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LibForge.Mesh
{
  public class HxMeshWriter : WriterBase<HxMesh>
  {
    public HxMeshWriter(Stream s) : base(s)
    {
    }

    const int kMeshFileVersion = 0xF;
    const int kVertexType = 6;
    public override void WriteStream(HxMesh v)
    {
      s.Write(Encoding.UTF8.GetBytes("HXMESH\r\n"), 0, 8);
      Write(1);
      Write(kMeshFileVersion);
      Write(kVertexType);
      Write((uint)v.Points.Length);
      Write((uint)v.Triangles.Length);
      // Keeping these all as 0 for now because they don't seem to be used for basic meshes
      Write(false); // Unknown
      Write(false); // Unknown
      Write(false); // Unknown
      Write(false); // Unknown
      Write(false); // keepMeshData
      Write(0u);    // vertexUsageFlags
      Write(0u);    // faceUsageFlags
      Write(0u);    // Unknown
      Write(v.Unknown1);
      Write(v.Unknown2);
      Write(v.Unknown3);
      Write(v.Unknown4);
      foreach (var p in v.Points)
      {
        Write(p.X);
        Write(p.Y);
        Write(p.Z);
        s.Write(new byte[32], 0, 32); // Unknown
        Write(s.FloatToHalf(p.U1));
        Write(s.FloatToHalf(p.V1));
        Write(s.FloatToHalf(p.U2));
        Write(s.FloatToHalf(p.V2));
      }
      foreach (var t in v.Triangles)
      {
        Write(t.V1);
        Write(t.V2);
        Write(t.V3);
      }
    }
  }
}
