using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LibForge.Extensions;

namespace LibForge.Milo
{
  // Subset of code taken from Mackiloha library
  public class MiloFile
  {
    private const uint ADDE_PADDING = 0xADDEADDE;

    public MiloFile(string name, string type)
    {
      Name = name;
      Type = type;
      Entries = new List<IMiloEntry>();
      Subdirectories = new List<MiloFile>();
    }

    public static MiloFile ReadFromStream(Stream stream)
    {
      long startingOffset = stream.Position; // You might not be starting at 0x0
      var structureType = (BlockStructure)stream.ReadUInt32LE();

      if (!(structureType == BlockStructure.MILO_A || structureType == BlockStructure.MILO_D))
        throw new Exception("Unsupported milo compression");

      int offset = stream.ReadInt32LE(); // Start of blocks
      int blockCount = stream.ReadInt32LE();
      stream.Seek(4, SeekOrigin.Current); // Skips max uncompressed size

      // Reads block sizes
      int totalSize;
      if (structureType == BlockStructure.MILO_A)
      {
        totalSize = Enumerable.Range(0, blockCount)
          .Select(x => stream.ReadInt32LE())
          .Sum();
      }
      else // Milo_D
      {
        // TODO: Implement zlib block inflation
        totalSize = Enumerable.Range(0, blockCount)
          .Select(x =>
          {
            var blockSize = stream.ReadInt32LE();
            var compressed = (blockSize & 0x01_00_00_00) == 0;
            
            if (compressed)
              throw new NotImplementedException("Zlib block inflation not implemented yet");
          
            return blockSize & 0xFF_FF_FF;
          })
          .Sum();
      }

      // Jumps to first block offset
      stream.Position = startingOffset + offset;

      using (var ms = new MemoryStream()) 
      {
        // Copies raw milo data
        stream.CopyTo(ms, totalSize);
        ms.Seek(0, SeekOrigin.Begin);
        return ParseDirectory(ms);
      }
    }

    private static MiloFile ParseDirectory(Stream stream)
    {
      int version = stream.ReadInt32BE();
      // I probably wrote this a year ago, I think I used Onyx as a reference to fix several errors.
      if (!(version == 25 || version == 28)) // RBN1 and RBN2 milos
        throw new NotSupportedException($"Milo directory version of {version} is not supported");

      string dirType = stream.ReadLengthUTF8(true), dirName = stream.ReadLengthUTF8(true);
      MiloFile milo = new MiloFile(dirName, dirType) { Version = version };

      int u1 = stream.ReadInt32BE();
      int u2 = stream.ReadInt32BE();

      // Reads entry types/names
      int count = stream.ReadInt32BE();
      string[] types = new string[count];
      string[] names = new string[count];

      for (int i = 0; i < count; i++)
      {
        types[i] = stream.ReadLengthUTF8(true);
        names[i] = stream.ReadLengthUTF8(true);
      }

      int u3 = stream.ReadInt32BE();

      // Check flag1: if next 4 bytes != 7 (expectedMatrixCount)
      int peek1 = stream.ReadInt32BE();
      if (peek1 != 7)
      {
        int u4 = peek1;
        string subname = stream.ReadLengthUTF8(true);
      }
      else
      {
        stream.Position -= 4;
      }

      // Check flag2: if next 4 bytes != 7 (expectedMatrixCount)
      int peek2 = stream.ReadInt32BE();
      if (peek2 != 7)
      {
        int u5 = peek2;
        int u6 = stream.ReadInt32BE();
      }
      else
      {
        stream.Position -= 4;
      }

      int matrixCount = stream.ReadInt32BE();
      // Skip matrices (each matrix is 12 floats = 48 bytes)
      stream.Position += matrixCount * 12 * 4;

      int u7 = stream.ReadInt32BE();
      byte u8 = stream.ReadUInt8();
      int u9 = stream.ReadInt32BE();

      int parentMiloCount = stream.ReadInt32BE();
      for (int i = 0; i < parentMiloCount; i++)
      {
        stream.ReadLengthUTF8(true);
      }

      byte u10 = stream.ReadUInt8();

      int subMiloCount = stream.ReadInt32BE();
      string[] subMiloNames = new string[subMiloCount];
      for (int i = 0; i < subMiloCount; i++)
      {
        subMiloNames[i] = stream.ReadLengthUTF8(true);
      }

      // Check u11: lookahead 1 byte == 1
      int flagByte = stream.ReadByte();
      if (flagByte == 1)
      {
        stream.Position -= 1;
        ushort u11 = stream.ReadUInt16BE();
      }
      else if (flagByte != -1)
      {
        stream.Position -= 1;
      }

      // Parse subdirectories recursively
      for (int i = 0; i < subMiloCount; i++)
      {
        var subdir = ParseDirectory(stream);
        milo.Subdirectories.Add(subdir);
      }

      // Skip unknown directory bytes delimited by ADDEADDE
      int unkSize = FindNext(stream, ADDE_PADDING);
      if (unkSize >= 0)
      {
        stream.Position += unkSize + 4;
      }

      // Reads each file
      for (int i = 0; i < count; i++)
      {
        int size = FindNext(stream, ADDE_PADDING);
        byte[] data = stream.ReadBytes(size);
        stream.Position += 4;

        if (types[i].Equals("CharLipSync", StringComparison.CurrentCultureIgnoreCase))
        {
          // Parse LipSync data
          using (var ms = new MemoryStream(data))
          {
            CharLipSync lipsync = CharLipSync.FromStream(ms, names[i]);
            milo.Entries.Add(lipsync);
          }
        }
      }

      return milo;
    }

    private static int FindNext(Stream stream, uint magic)
    {
      long start = stream.Position, currentPosition = stream.Position;
      uint currentMagic = 0;

      while (magic != currentMagic)
      {
        if (stream.Position == stream.Length)
        {
          // Couldn't find it
          stream.Seek(start, SeekOrigin.Begin);
          return -1;
        }

        currentMagic = (uint)((currentMagic << 8) | (byte)stream.ReadByte());
        currentPosition++;
      }
      
      stream.Seek(start, SeekOrigin.Begin);
      return (int)((currentPosition - 4) - start);
    }

    public int Version { get; set; }
    public string Name { get; }
    public string Type { get; }

    public List<IMiloEntry> Entries { get; }
    public List<MiloFile> Subdirectories { get; }

    public IEnumerable<IMiloEntry> GetAllEntries()
    {
      foreach (var entry in Entries)
        yield return entry;

      foreach (var subdir in Subdirectories)
      {
        foreach (var entry in subdir.GetAllEntries())
          yield return entry;
      }
    }

    public IEnumerable<T> GetAllEntries<T>() where T : IMiloEntry
    {
      return GetAllEntries().OfType<T>();
    }

    public MiloFile FindDirectory(string name)
    {
      if (Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        return this;

      foreach (var subdir in Subdirectories)
      {
        var found = subdir.FindDirectory(name);
        if (found != null)
          return found;
      }

      return null;
    }
  }
}
