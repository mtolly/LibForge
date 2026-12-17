using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using LibForge.Extensions;

namespace LibForge.Milo
{
  // Subset of code taken from Mackiloha library
  public class MiloFile
  {
    private const uint ADDE_PADDING = 0xADDEADDE;
    private const uint MAX_BLOCK_SIZE = 1u << 24; // 0x01000000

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
      // In theory, there shouldn't be any .milo files with a different format, 
      // I just included that in case there’s some other edge case.
      if (structureType != BlockStructure.MILO_A &&
          structureType != BlockStructure.MILO_B &&
          structureType != BlockStructure.MILO_C &&
          structureType != BlockStructure.MILO_D)
      {
        throw new InvalidDataException($"Unrecognized .milo compression: 0x{(uint)structureType:X8}");
      }

      uint offset = stream.ReadUInt32LE(); // Start of blocks
      int blockCount = stream.ReadInt32LE();
      stream.Seek(4, SeekOrigin.Current); // Skips max uncompressed size

      // Reads block sizes and compression flags
      var blocks = new (int Size, bool Compressed)[blockCount];
      for (int i = 0; i < blockCount; i++)
      {
        uint rawSize = stream.ReadUInt32LE();
        switch (structureType)
        {
          case BlockStructure.MILO_A:
            blocks[i] = ((int)rawSize, false);
            break;
          case BlockStructure.MILO_D:
            bool compressed = (rawSize & MAX_BLOCK_SIZE) == 0;
            int size = (int)(rawSize & ~MAX_BLOCK_SIZE);
            blocks[i] = (size, compressed);
            break;
          default: // MILO_B, MILO_C
            blocks[i] = ((int)rawSize, true);
            break;
        }
      }

      // Jumps to first block offset
      stream.Position = startingOffset + offset;

      using (var ms = new MemoryStream())
      {
        foreach (var (size, compressed) in blocks)
        {
          byte[] blockData = ReadExact(stream, size);
          if (compressed)
          {
            DecompressBlock(structureType, blockData, ms);
          }
          else
          {
            ms.Write(blockData, 0, blockData.Length);
          }
        }

        ms.Seek(0, SeekOrigin.Begin);
        return ParseDirectory(ms);
      }
    }

    private static void DecompressBlock(BlockStructure compression, byte[] blockData, Stream output)
    {
      switch (compression)
      {
        case BlockStructure.MILO_A:
          output.Write(blockData, 0, blockData.Length);
          break;
        case BlockStructure.MILO_B:
          InflateRawDeflate(blockData, 0, blockData.Length, output);
          break;
        case BlockStructure.MILO_C:
          using (var input = new MemoryStream(blockData, writable: false))
          using (var gzip = new GZipStream(input, CompressionMode.Decompress))
          {
            gzip.CopyTo(output);
          }
          break;
        case BlockStructure.MILO_D:
          if (blockData.Length < 4)
            throw new InvalidDataException("MILO_D compressed block is too short");
          // Skip the 4-byte little-endian uncompressed size prefix. DeflateStream stops at the end-of-block marker
          InflateRawDeflate(blockData, 4, blockData.Length - 4, output);
          break;
      }
    }

    private static void InflateRawDeflate(byte[] data, int offset, int count, Stream output)
    {
      if (count == 0)
        return;

      using (var input = new MemoryStream(data, offset, count, writable: false))
      using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
      {
        deflate.CopyTo(output);
      }
    }

    private static byte[] ReadExact(Stream stream, int count)
    {
      byte[] buffer = new byte[count];
      int totalRead = 0;
      while (totalRead < count)
      {
        int read = stream.Read(buffer, totalRead, count - totalRead);
        if (read == 0)
          throw new EndOfStreamException($"Unexpected end of stream while reading {count} bytes");
        totalRead += read;
      }
      return buffer;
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

      long afterEntriesPos = stream.Position;
      if (TryReadDirectoryHeader(stream, out int subMiloCount))
      {
        // Parse subdirectories recursively
        for (int i = 0; i < subMiloCount; i++)
        {
          var subdir = ParseDirectory(stream);
          milo.Subdirectories.Add(subdir);
        }
      }
      else
      {
        stream.Position = afterEntriesPos;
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
        if (size < 0)
          break;
        byte[] data = ReadExact(stream, size);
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
    // This shouldn't have been a problem, were it not for the RB3 beta Milos.
    private static bool LooksLikeSubdirHeader(Stream stream)
    {
      long saved = stream.Position;
      try
      {
        if (saved + 8 > stream.Length)
          return false;

        int ver = stream.ReadInt32BE();
        if (ver != 25 && ver != 28)
          return false;

        int typeLen = stream.ReadInt32BE();
        if (typeLen < 1 || typeLen > 64 || stream.Position + typeLen > stream.Length)
          return false;

        byte[] typeBytes = ReadExact(stream, typeLen);
        for (int i = 0; i < typeBytes.Length; i++)
        {
          if (typeBytes[i] < 0x20 || typeBytes[i] > 0x7E)
            return false;
        }
        return true;
      }
      finally
      {
        stream.Position = saved;
      }
    }

    private static bool TryPeekInt32BE(Stream stream, long pos, out int value)
    {
      value = 0;
      if (pos < 0 || pos + 4 > stream.Length)
        return false;
      long saved = stream.Position;
      stream.Position = pos;
      value = stream.ReadInt32BE();
      stream.Position = saved;
      return true;
    }

    private static bool TryReadLengthUTF8BE(Stream stream, out string value)
    {
      value = null;
      if (stream.Position + 4 > stream.Length)
        return false;
      int len = stream.ReadInt32BE();
      if (len < 0 || stream.Position + len > stream.Length)
        return false;
      byte[] bytes = ReadExact(stream, len);
      value = Encoding.UTF8.GetString(bytes);
      return true;
    }

    private static bool TryReadDirectoryHeader(Stream stream, out int subMiloCount)
    {
      subMiloCount = 0;

      if (stream.Position + 4 > stream.Length)
        return false;
      int u3 = stream.ReadInt32BE();

      // Check flag1: if next 4 bytes != 7 (expectedMatrixCount)
      if (stream.Position + 4 > stream.Length)
        return false;
      int peek1 = stream.ReadInt32BE();
      if (peek1 != 7)
      {
        if (!TryReadLengthUTF8BE(stream, out _))
          return false;
      }
      else
      {
        stream.Position -= 4;
      }

      // Check flag2: if next 4 bytes != 7 (expectedMatrixCount)
      // ObjectDir rev <= 26 has 1 byte after u5 before matrixCount=7; rev >= 27 has 4 bytes (u6)
      if (stream.Position + 4 > stream.Length)
        return false;
      int peek2 = stream.ReadInt32BE();
      if (peek2 != 7)
      {
        long afterU5 = stream.Position;
        if (u3 <= 26)
        {
          if (TryPeekInt32BE(stream, afterU5 + 1, out int m1) && m1 == 7)
            stream.Position = afterU5 + 1;
          else if (afterU5 + 4 <= stream.Length)
            stream.Position = afterU5 + 4;
          else if (afterU5 + 1 <= stream.Length)
            stream.Position = afterU5 + 1;
          else
            return false;
        }
        else
        {
          if (TryPeekInt32BE(stream, afterU5 + 4, out int m4) && m4 == 7)
            stream.Position = afterU5 + 4;
          else if (TryPeekInt32BE(stream, afterU5 + 1, out int m1) && m1 == 7)
            stream.Position = afterU5 + 1;
          else if (afterU5 + 4 <= stream.Length)
            stream.Position = afterU5 + 4;
          else
            return false;
        }
      }
      else
      {
        stream.Position -= 4;
      }

      if (stream.Position + 4 > stream.Length)
        return false;
      int matrixCount = stream.ReadInt32BE();
      if (matrixCount < 0)
        return false;
      long matrixBytes = (long)matrixCount * 48L;
      if (stream.Position + matrixBytes > stream.Length)
        return false;
      stream.Position += matrixBytes;

      if (stream.Position + 9 > stream.Length)
        return false;
      stream.ReadInt32BE(); // u7
      stream.ReadUInt8();   // u8
      stream.ReadInt32BE(); // u9

      if (stream.Position + 4 > stream.Length)
        return false;
      int parentMiloCount = stream.ReadInt32BE();
      if (parentMiloCount < 0 || parentMiloCount > 1000)
        return false;
      for (int i = 0; i < parentMiloCount; i++)
      {
        if (!TryReadLengthUTF8BE(stream, out _))
          return false;
      }

      if (stream.Position + 1 > stream.Length)
        return false;
      stream.ReadUInt8(); // u10

      if (stream.Position + 4 > stream.Length)
        return false;
      int subCount = stream.ReadInt32BE();
      if (subCount < 0 || subCount > 1000)
        return false;
      for (int i = 0; i < subCount; i++)
      {
        if (!TryReadLengthUTF8BE(stream, out _))
          return false;
      }

      long afterSubNamesPos = stream.Position;

      // Check u11: lookahead 1 byte == 1
      int flagByte = stream.ReadByte();
      if (flagByte == 1)
      {
        stream.Position -= 1;
        if (stream.Position + 2 > stream.Length)
          return false;
        stream.ReadUInt16BE();
      }
      else if (flagByte != -1)
      {
        stream.Position -= 1;
      }

      if (subCount > 0 && !LooksLikeSubdirHeader(stream))
      {
        bool foundSubdir = false;
        for (int delta = 0; delta <= 32; delta++)
        {
          if (afterSubNamesPos + delta > stream.Length)
            break;
          stream.Position = afterSubNamesPos + delta;
          if (LooksLikeSubdirHeader(stream))
          {
            foundSubdir = true;
            break;
          }
        }
        if (!foundSubdir)
        {
          stream.Position = afterSubNamesPos;
          return false;
        }
      }

      if (stream.Position > stream.Length)
        return false;
      if (subCount == 0 && FindNext(stream, ADDE_PADDING) < 0)
        return false;

      subMiloCount = subCount;
      return true;
    }

    private static int FindNext(Stream stream, uint magic)
    {
      long start = stream.Position, currentPosition = stream.Position;
      uint currentMagic = 0;

      while (magic != currentMagic)
      {
        if (stream.Position >= stream.Length)
        {
          // Couldn't find it
          stream.Seek(start, SeekOrigin.Begin);
          return -1;
        }

        int b = stream.ReadByte();
        if (b == -1)
        {
          stream.Seek(start, SeekOrigin.Begin);
          return -1;
        }

        currentMagic = (uint)((currentMagic << 8) | (byte)b);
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
