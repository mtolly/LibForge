using DtxCS;
using MidiCS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LibForge.Engine;
using LibForge.Extensions;
using LibForge.Midi;
using LibForge.Milo;

using DataArray = DtxCS.DataTypes.DataArray;
using DataAtom = DtxCS.DataTypes.DataAtom;
using DataSymbol = DtxCS.DataTypes.DataSymbol;

namespace LibForge.RBSong
{
  static class RBSongConverter
  {
    static StructType vec3 = StructType.FromData(DTX.FromDtaString("define vec3 (props (x float) (y float) (z float))"));
    static StructType xfm_type = StructType.FromData(DTX.FromDtaString(
      @"define xfm
            (props
              (basis_x vec3)
              (basis_y vec3)
              (basis_z vec3)
              (translate vec3))"));
    static Component editorComponent = new Component
    {
      Name1 = "Editor",
      Name2 = "Editor",
      Rev = 3,
      Unknown2 = 2,
      Props = new[]
        {
          new Property("capabilities", new UIntValue(50))
        }
    };

    static Component entityHeaderComponent = new Component
    {
      Name1 = "EntityHeader",
      Name2 = "EntityHeader",
      Rev = 3,
      Unknown2 = 1,
      Props = new[]
        {
          new Property("copy_on_instance", new BoolValue(true)),
          new Property("drives_parent", new BoolValue(false)),
          new Property("static", new BoolValue(false)),
          new Property("instance_polling_mode", new IntValue(0)),
          new Property("num_instances", new IntValue(0)),
          new Property("num_meshes", new IntValue(0)),
          new Property("num_particles", new IntValue(0)),
          new Property("num_propanims", new IntValue(0)),
          new Property("num_lights", new IntValue(0)),
          new Property("num_verts", new IntValue(0)),
          new Property("num_faces", new IntValue(0)),
          new Property("changelist", new IntValue(0)),
          new Property("icon_cam_initialized", new BoolValue(false)),
          new Property("icon_cam_near", new FloatValue(0.1f)),
          new Property("icon_cam_far", new FloatValue(1000f)),
          new Property("icon_cam_xfm", StructValue.FromData(xfm_type, DTX.FromDtaString(
            @"(basis_x ((x 1.0) (y 0.0) (z 0.0)))
              (basis_y ((x 0.0) (y 1.0) (z 0.0)))
              (basis_z ((x 0.0) (y 0.0) (z 1.0)))
              (translate ((x 0.0) (y 0.0) (z 0.0)))"))),
          new Property("icon_data",
            new ArrayValue(new ArrayType{ElementType = PrimitiveType.Byte, InternalType = DataType.Uint8 | DataType.Array }, new Value[] { }))
        }
    };

    public static RBSongResource MakeRBSong(DtxCS.DataTypes.DataArray array, MidiFile mf, MiloFile milo = null)
    {
      var drumBank = array.Array("drum_bank")?.Any(1)
        .Replace("sfx", "fusion/patches")
        .Replace("_bank.milo", ".fusion")
        ?? "fusion/patches/kit01.fusion";
      var failsound = array.Array("band_fail_cue")?.Any(1)
        .Replace(".cue", "")
        ?? "band_fail_rock"; //I’m not sure if this has any effect on RB4, but I’ll include it anyway, just like how RB3 DLC is handled in RB4.
      var animtempo = array.Array("anim_tempo")?.Any(1)
        switch
        {
          "kTempoSlow" or "16" => "slow",
          "kTempoMedium" or "32" => "medium",
          "kTempoFast" or "64" => "fast",
          _ => "medium" // in the case of unusual values created by the community
        };
      var percussionBank = array.Array("bank")?.Any(1)
        .Replace("sfx/", "fusion/patches/vox_perc_")
        .Replace("_bank.milo", ".fusion")
        ?? "fusion/patches/vox_perc_tambourine.fusion";

      var rootObject = new GameObject
      {
        Id = new GameObjectId { Index = 0, Layer = 0 },
        Rev = 2,
        Name = "root",
        Components = new Component[] {
          editorComponent,
          entityHeaderComponent,
          new Component
          {
            Rev = 3,
            Name1 = "RBSongMetadata",
            Name2 = "RBSongMetadata",
            Unknown2 = 4,
            Props = new[]
            {
              new Property("tempo", new SymbolValue(animtempo)),
              new Property("vocal_tonic_note", new LongValue(array.Array("vocal_tonic_note")?.Int(1) ?? 0)),
              new Property("vocal_track_scroll_duration_ms", new LongValue(array.Array("song_scroll_speed")?.Int(1) ?? 2300)),
              new Property("global_tuning_offset", new FloatValue(array.Array("tuning_offset_cents")?.Number(1) ?? 0)),
              new Property("band_fail_sound_event", new SymbolValue(failsound)),
              new Property("vocal_percussion_patch", new ResourcePathValue(percussionBank)),
              new Property("drum_kit_patch", new ResourcePathValue(drumBank)),
              new Property("improv_solo_patch", new SymbolValue(array.Array("improv_solo_style")?.Any(1) ?? "gtrsolo_amer_03")),
              new Property("dynamic_drum_fill_override", new IntValue(array.Array("dynamic_drum_fill_override")?.Int(1) ?? 10)),// I need to document this
              new Property("improv_solo_volume_db", new FloatValue(array.Array("improv_solo_volume")?.Number(1) ?? -9))
            }
          },
          new Component
          {
            Rev = 3,
            Name1 = "RBVenueAuthoring",
            Name2 = "RBVenueAuthoring",
            Unknown2 = 0,
            Props = new[]
            {
              new Property("part2_instrument", new IntValue(2)),
              new Property("part3_instrument", new IntValue(0)),
              new Property("part4_instrument", new IntValue(1))
            }
          }
        }
      };

      var layer0Objects = new List<GameObject> { rootObject };
      layer0Objects.AddRange(ExtractLipSyncGameObjects(milo));

      var animations = ExtractVenuePropAnimsFromMidi(mf, array);
      return new RBSongResource
      {
        Version = 0xE,
        Entity = new Entity
        {
          Version = 0x14,
          Layers = new[] {
            new EntityLayer
            {
              Version = 0x14,
              fileSlotIndex = 0,
              TotalObjectLayers = (short)layer0Objects.Count,
              Objects = layer0Objects.ToArray(),
            },
          }
        },
        InlineLayerNames = new string[] { "" },
        InlineResourceLayers = new[] {
          new Resource[] {
            new PropAnimResource()
            {
              Path = "venue_authoring_data",
              Version = 0xE,
              InlineLayerNames = new string[] { "" },
              InlineResourceLayers = new Resource[][] { new Resource[] { } },
              Entity = new Entity
              {
                Version = 0x14,
                Layers = new[]
                {
                  new EntityLayer
                  {
                    Version = 0x14,
                    fileSlotIndex = 0,
                    TotalObjectLayers = (short)animations.Length,
                    Objects = animations,
                  }
                }
              }
            }
          }
        }
      };
    }
    // Initially, we place the lipsync into the .lipsync file, following Maxton’s research
    // But this led to some errors, such as the mouth opening too wide or failing to show the appropriate expression. 
    // Including lipsync for the songs is intended to mirror the official dlc conversions from RB3 to RB4
    static List<GameObject> ExtractLipSyncGameObjects(MiloFile milo) 
    {
        var lipObjects = new List<GameObject>();
        var miloLips = milo?.GetAllEntries<CharLipSync>().ToList();
        if (miloLips == null || miloLips.Count == 0) return lipObjects;

        CharLipSync Find(string prefix) => miloLips.FirstOrDefault(x => x.Name.StartsWith(prefix));
        var parts = new[] { "song", "part2", "part3", "part4" } // We're simply looking for lipsyncs
            .Select(name => (Name: name, Lip: Find(name) ?? (name == "song" ? miloLips[0] : null)))
            .Where(x => x.Lip != null)
            .ToList();

        for (int p = 0; p < parts.Count; p++)
        {
            var (name, lip) = parts[p];
            int frameCount = lip.Frames?.Length ?? 0;
            if (frameCount == 0 || lip.Visemes == null || lip.Visemes.Length == 0) continue;

            var visemeList = lip.Visemes.Select(v => v.ToLowerInvariant()).ToList();
            var visemeMap = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            for (int v = 0; v < visemeList.Count; v++)
                if (!visemeMap.ContainsKey(visemeList[v])) visemeMap[visemeList[v]] = (byte)v;

            var dataBytes = new List<byte>();
            foreach (var frame in lip.Frames)
            {
                int countIdx = dataBytes.Count;
                dataBytes.Add(0);
                if (frame.Events == null) continue;

                foreach (var ev in frame.Events)
                {
                    if (visemeMap.TryGetValue(ev.VisemeName, out byte vIndex))
                    {
                        dataBytes.Add(vIndex);
                        dataBytes.Add(ev.Weight);
                        dataBytes[countIdx]++;
                    }
                }
            }

            short indexpart = (short)(p + 1);
            lipObjects.Add(new GameObject
            {
                Id = new GameObjectId { Index = indexpart, Layer = indexpart },
                Rev = 2,
                Name = name,
                Components = new[]
                {
                    editorComponent,
                    new Component
                    {
                        Rev = 3, 
                        Name1 = "RBCharLipSync", 
                        Name2 = "RBCharLipSync", 
                        Unknown2 = 0,
                        Props = new[]
                        {
                            new Property("visemes", new ArrayValue(
                                new ArrayType { ElementType = PrimitiveType.Symbol, InternalType = DataType.Array | DataType.Symbol },
                                visemeList.Select(v => (Value)new SymbolValue(v)).ToArray())),
                            new Property("data", new ArrayValue(
                                new ArrayType { ElementType = PrimitiveType.Byte, InternalType = DataType.Array | DataType.Uint8 },
                                dataBytes.Select(b => (Value)new ByteValue(b)).ToArray())),
                            new Property("frames", new IntValue(frameCount))
                        }
                    }
                }
            });
        } 
        return lipObjects;
    }

    static StructType propKeysType = StructType.FromData(DTX.FromDtaString(
        @"define propkeys
          (props
            (keys array (item struct (props (frame float) (value symbol))))
            (interpolation int)
            (driven_prop driven_prop))"));

    /// <summary>
    /// Creates a PropKeys struct from the given keyframes
    /// </summary>
    static StructValue MakeAnimProps(string drivenProp, List<(float Frame, string Value)> frames)
    {
      var propkeys = DTX.FromDtaString(
         "(keys ()) " +
         "(interpolation 0) " +
         $"(driven_prop (0 0 RBVenueAuthoring 0 1 {drivenProp}))");
      var keyframes = propkeys.Array("keys").Array(1);
      foreach (var (frame, value) in frames)
      {
        var keyframe = new DataArray();
        keyframe.AddNode(new DataAtom(frame));
        keyframe.AddNode(DataSymbol.Symbol(value));
        keyframes.AddNode(keyframe);
      }
      return StructValue.FromData(propKeysType, propkeys);
    }
  #region Venue_stuffs
    static readonly string[] VenueAnimOrder =
    {
      "bass_intensity",
      "guitar_intensity",
      "drum_intensity",
      "mic_intensity",
      "keyboard_intensity",
      "shot_5",
      "shot_bg",
      "shot_bk",
      "shot_gk",
      "crowd",
      "world_event",
      "lightpreset",
      "postproc",
      "lightpreset_keyframe",
      "spot_guitar",
      "spot_bass",
      "spot_drums",
      "spot_keyboard",
      "spot_vocal",
      "part2_sing",
      "part3_sing",
      "part4_sing",
      "stagekit_fog"
    };

    static readonly Dictionary<string, string> TrackToIntensityProp = new(StringComparer.Ordinal)
    {
      { "PART BASS", "bass_intensity" },
      { "PART GUITAR", "guitar_intensity" },
      { "PART DRUMS", "drum_intensity" },
      { "PART VOCALS", "mic_intensity" },
      { "PART KEYS", "keyboard_intensity" }
    };

    static readonly Dictionary<string, string> IntensityEventMap = new(StringComparer.Ordinal)
    {
      // All
      { "[idle_realtime]", "idle_realtime" },
      { "[idle]", "idle" },
      { "[idle_intense]", "idle_intense" },
      { "[play]", "play" },
      { "[mellow]", "mellow" },
      { "[intense]", "intense" },
      // Guitar/bass only
      { "[play_solo]", "play_solo" },
      // Vocal only
      { "[tambourine_start]", "tambourine_start" },
      { "[tambourine_end]", "tambourine_end" },
      { "[cowbell_start]", "cowbell_start" },
      { "[cowbell_end]", "cowbell_end" },
      { "[clap_start]", "clap_start" },
      { "[clap_end]", "clap_end" },
      // Drum only
      { "[ride_side_true]", "ride_side_true" },
      { "[ride_side_false]", "ride_side_false" }
    };

    static readonly HashSet<string> BandCrowdEvents = new(StringComparer.Ordinal)
    {
      "crowd_realtime", "crowd_mellow", "crowd_normal", "crowd_intense",
      "crowd_lighters_on", "crowd_lighters_off",
      "crowd_horns_on", "crowd_horns_off",
      "crowd_fists_on", "crowd_fists_off"
    };

    static readonly HashSet<string> WorldEventCategories = new(StringComparer.Ordinal)
    {
      "versechorus", "chorus", "verse", "bonusfx", "bonusfx_optional", "none" //This was seen in Misery Business and Bohemian Rhapsody
    };

    static readonly Dictionary<int, (string Prop, string OnValue, string OffValue)> VenueNoteMap = new()
    {
      { 37, ("spot_bass", "on", "off") },
      { 38, ("spot_drums", "on", "off") },
      { 39, ("spot_guitar", "on", "off") },
      { 40, ("spot_vocal", "on", "off") },
      { 41, ("spot_keyboard", "on", "off") },
      { 85, ("part3_sing", "singalong_on", "singalong_off") }, // Bass singalong
      { 86, ("part4_sing", "singalong_on", "singalong_off") }, // Drum singalong
      { 87, ("part2_sing", "singalong_on", "singalong_off") }  // Guitar singalong
    };
  #endregion
    static readonly Component propAnimEditorComponent = new Component
    {
      Rev = 3,
      Name1 = "Editor",
      Name2 = "Editor",
      Unknown2 = 2,
      Props = new[] { new Property("capabilities", new UIntValue(62)) }
    };

    static readonly StructType propAnimHeaderType = StructType.FromData(DTX.FromDtaString(
      @"(props 
          (frame_range_start float)
          (frame_range_end float)
          (time_units int)
          (is_looping bool))"));

    static List<uint> ExtractBeatTicks(MidiFile mf)
    {
      var beatTicks = new List<uint>();
      var beatTrack = mf.Tracks.FirstOrDefault(t => t.Name == "BEAT");
      if (beatTrack != null)
      {
        var abs = MidiHelper.ToAbsolute(beatTrack.Messages);
        foreach (var msg in abs)
        {
          if (msg is MidiCS.Events.NoteOnEvent n && (n.Key == 12 || n.Key == 13))
          {
            beatTicks.Add((uint)n.DeltaTime);
          }
        }
        beatTicks.Sort();
      }
      return beatTicks;
    }
    // TODO
    // I used Addy’s script as a base to get a better understanding of rbsong 
    // although it’s more similar to a .anim file, this approach worked better for me.
    static float GetFrameFromTick(uint tick, List<uint> beatTicks, int tpqn)
    {
      if (beatTicks == null || beatTicks.Count <= 1)
        return (float)tick / Math.Max(1, tpqn);

      if (tick <= beatTicks[0])
        return (float)tick / Math.Max(1, beatTicks[0]);

      int lastIndex = beatTicks.Count - 1;
      if (tick >= beatTicks[lastIndex])
      {
        uint lastStart = beatTicks[lastIndex];
        uint prevStart = beatTicks[lastIndex - 1];
        uint delta = lastStart > prevStart ? lastStart - prevStart : (uint)Math.Max(1, tpqn);
        return lastIndex + (float)(tick - lastStart) / delta;
      }

      int idx = beatTicks.BinarySearch(tick);
      if (idx < 0)
      {
        idx = ~idx - 1;
      }
      else
      {
        while (idx + 1 < lastIndex && beatTicks[idx + 1] == tick)
          idx++;
      }

      uint start = beatTicks[idx];
      uint end = beatTicks[idx + 1];
      float frac = end > start ? (float)(tick - start) / (end - start) : 0f;
      return idx + frac;
    }

    static GameObject[] ExtractVenuePropAnimsFromMidi(MidiFile mf, DataArray array)
    {
      var beatTicks = ExtractBeatTicks(mf);
      var processedTracks = new Midi.MidiHelper().ProcessTracks(mf);
      int tpqn = mf.TicksPerQN;

      var animTracks = VenueAnimOrder.ToDictionary(
        prop => prop,
        prop => new List<(float Frame, string Value)> { (0f, GetDefaultVenueValue(prop)) });

      void PopulatePlayerIntensities()
      {
        foreach (var track in processedTracks)
        {
          if (!TrackToIntensityProp.TryGetValue(track.Name, out var targetProp))
            continue;

          var frames = animTracks[targetProp];
          foreach (var item in track.Items)
          {
            if (item is Midi.MidiText text && IntensityEventMap.TryGetValue(text.Text, out var intensity))
            {
              frames.Add((GetFrameFromTick(item.StartTicks, beatTicks, tpqn), intensity));
            }
          }
        }
      }

      void PopulateVenueAnims()
      {
        string altvenue = array.Array("rb4_venue")?.Any(1);
        bool venuerb4 = altvenue == "1" || altvenue == "TRUE";
        var venueTrack = processedTracks.FirstOrDefault(t => t.Name == (venuerb4 ? "VENUE_RB4" : "VENUE"));
        if (venueTrack != null && venueTrack.Items.OfType<Midi.MidiNote>().Any(n => n.Key == 60))
          return;

        var eventsTrack = processedTracks.FirstOrDefault(t => t.Name == "EVENTS");
        if (eventsTrack != null)
        {
          foreach (var textItem in eventsTrack.Items.OfType<Midi.MidiText>())
          {
            string inner = StripBrackets(textItem.Text);
            if (BandCrowdEvents.Contains(inner))
            {
              animTracks["crowd"].Add((GetFrameFromTick(textItem.StartTicks, beatTicks, tpqn), inner));
            }
          }
        }

        if (venueTrack == null)
          return;

        foreach (var item in venueTrack.Items)
        {
          float startFrame = GetFrameFromTick(item.StartTicks, beatTicks, tpqn);

          if (item is Midi.MidiNote note)
          {
            if (VenueNoteMap.TryGetValue(note.Key, out var mapping))
            {
              float endFrame = GetFrameFromTick(note.StartTicks + (uint)note.LengthTicks, beatTicks, tpqn);
              var targetList = animTracks[mapping.Prop];
              targetList.Add((startFrame, mapping.OnValue));
              targetList.Add((endFrame, mapping.OffValue));
            }
          }
          else if (item is Midi.MidiText textItem)
          {
            ParseVenueTextEvent(StripBrackets(textItem.Text), startFrame, animTracks);
          }
        }
      }

      PopulatePlayerIntensities();
      PopulateVenueAnims();

      var objs = new List<GameObject>(VenueAnimOrder.Length + 1)
      {
        CreatePropAnimRoot()
      };

      short index = 1;
      foreach (var prop in VenueAnimOrder)
      {
        objs.Add(new GameObject
        {
          Id = new GameObjectId { Index = index, Layer = index++ },
          Rev = 2,
          Name = "Keys type 11",
          Components = new[]
          {
            propAnimEditorComponent,
            new Component
            {
              Rev = 3,
              Name1 = "PropKeysSymCom",
              Name2 = "PropKeys",
              Unknown2 = 0,
              Props = MakeAnimProps(prop, animTracks[prop]).Props
            }
          }
        });
      }

      return objs.ToArray();
    }

    static GameObject CreatePropAnimRoot()
    {
      var headerProps = StructValue.FromData(
        propAnimHeaderType,
        DTX.FromDtaString(
          @"(frame_range_start 3.402823E+38)
            (frame_range_end -3.402823E+38)
            (time_units 0)
            (is_looping 0)")).Props;

      return new GameObject
      {
        Id = new GameObjectId { Index = 0, Layer = 0 },
        Rev = 2,
        Name = "root",
        Components = new[]
        {
          editorComponent,
          entityHeaderComponent,
          new Component
          {
            Rev = 3,
            Name1 = "PropAnim",
            Name2 = "PropAnim",
            Unknown2 = 0,
            Props = headerProps
          }
        }
      };
    }
    
    //This comes from milomod, though it’s a bit cleaner.
    static void ParseVenueTextEvent(
      string inner,
      float frame,
      Dictionary<string, List<(float Frame, string Value)>> animTracks)
    {
      if (inner.StartsWith("lighting", StringComparison.Ordinal))
      {
        string preset = inner.Substring("lighting".Length).Trim().Trim('(', ')').Trim();

        if (string.IsNullOrEmpty(preset)) preset = "silhouettes_spot";
        
        animTracks["lightpreset"].Add((frame, preset));
      }
      else if (inner == "next" || inner == "prev" || inner == "first")
      {
        animTracks["lightpreset_keyframe"].Add((frame, inner));
      }
      else if (WorldEventCategories.Contains(inner))
      {
        animTracks["world_event"].Add((frame, inner));
      }
      else if (inner.EndsWith(".pp", StringComparison.Ordinal))
      {
        string pp = inner.Substring(0, inner.Length - 3).ToLowerInvariant();
        animTracks["postproc"].Add((frame, pp));
      }
      else if (inner == "FogOn" || inner == "FogOff")
      {
        animTracks["stagekit_fog"].Add((frame, inner == "FogOn" ? "on" : "off"));
      }
      else if (IsCameraShot(inner))
      {
        animTracks["shot_5"].Add((frame, inner));

        if (IsValidShotForBg(inner)) animTracks["shot_bg"].Add((frame, inner));
        if (IsValidShotForBk(inner)) animTracks["shot_bk"].Add((frame, inner));
        if (IsValidShotForGk(inner)) animTracks["shot_gk"].Add((frame, inner));
      }
    }

    static string StripBrackets(string text) => text.Trim().Trim('[', ']').Trim();

    static bool IsCameraShot(string shot) =>
      shot.StartsWith("directed_", StringComparison.Ordinal) || shot.StartsWith("coop_", StringComparison.Ordinal);

    static bool IsValidShotForBg(string shot) => !ContainsAny(shot, "k_", "_gk", "_bk", "_kv", "keys");

    static bool IsValidShotForBk(string shot) => !ContainsAny(shot, "g_", "_gv", "_bg", "_gk", "_guitar", "crowd_g");

    static bool IsValidShotForGk(string shot) => !ContainsAny(shot, "b_", "_bv", "_bg", "_bk", "_bass", "crowd_b");

    static bool ContainsAny(string source, params string[] tokens)
    {
      foreach (var token in tokens)
      {
        if (source.Contains(token))
          return true;
      }
      return false;
    }

    static string GetDefaultVenueValue(string prop)
    {
      switch (prop)
      {
        case "bass_intensity":
        case "guitar_intensity":
        case "drum_intensity":
        case "keyboard_intensity":
        case "mic_intensity":
          return "idle_realtime";
        case "shot_bg":
        case "shot_bk":
        case "shot_gk":
        case "shot_5":
          return "coop_all_far";
        case "crowd":
          return "crowd_realtime";
        case "world_event":
          return "none";
        case "lightpreset":
          return "silhouettes_spot";
        case "postproc":
          return "profilm_a";
        case "lightpreset_keyframe":
          return "none";
        case "spot_bass":
        case "spot_guitar":
        case "spot_drums":
        case "spot_keyboard":
        case "spot_vocal":
        case "stagekit_fog":
          return "off";
        case "part2_sing":
        case "part3_sing":
        case "part4_sing":
          return "singalong_off";
        default:
          return "none";
      }
    }
  }
}