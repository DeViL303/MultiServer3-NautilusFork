// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class TypeMap
  {
    private readonly Type[] types;
    public readonly int NIL;
    public readonly int BOOLEAN;
    public readonly int FALSE;
    public readonly int TRUE;
    public readonly int NUMBER;
    public readonly int FLOAT;
    public readonly int INTEGER;
    public readonly int STRING;
    public readonly int SHORT_STRING;
    public readonly int LONG_STRING;

    public static readonly int UNMAPPED = -1;

    private static readonly int VARIANT = (1 << 4);

    public TypeMap(Version.TypeMapType version) {
      bool split_string = false;
      bool split_number = false;
      bool split_boolean = false;
      bool reverse_number = false;
      switch(version) {
        case Version.TypeMapType.LUA50:
          break;
        case Version.TypeMapType.LUA52:
          split_string = true;
          break;
        case Version.TypeMapType.LUA53:
          split_string = true;
          split_number = true;
          break;
        case Version.TypeMapType.LUA54:
          split_string = true;
          split_number = true;
          split_boolean = true;
          reverse_number = true;
          break;
      }
      types = new Type[split_string ? (5 + VARIANT) : 5];
      types[0] = Type.NIL;
      NIL = 0;
      if(!split_boolean) {
        BOOLEAN = 1;
        FALSE = UNMAPPED;
        TRUE = UNMAPPED;
        types[BOOLEAN] = Type.BOOLEAN;
      } else {
        BOOLEAN = UNMAPPED;
        FALSE = 1;
        TRUE = 1 | VARIANT;
        types[FALSE] = Type.FALSE;
        types[TRUE] = Type.TRUE;
      }
      if(!split_number) {
        NUMBER = 3;
        FLOAT = UNMAPPED;
        INTEGER = UNMAPPED;
        types[NUMBER] = Type.NUMBER;
      } else {
        NUMBER = UNMAPPED;
        if(!reverse_number) {
          FLOAT = 3;
          INTEGER = 3 | VARIANT;
        } else {
          INTEGER = 3;
          FLOAT = 3 | VARIANT;
        }
        types[FLOAT] = Type.FLOAT;
        types[INTEGER] = Type.INTEGER;
      }
      if(!split_string) {
        STRING = 4;
        SHORT_STRING = UNMAPPED;
        LONG_STRING = UNMAPPED;
        types[STRING] = Type.STRING;
      } else {
        STRING = UNMAPPED;
        SHORT_STRING = 4;
        LONG_STRING = 4 | VARIANT;
        types[SHORT_STRING] = Type.SHORT_STRING;
        types[LONG_STRING] = Type.LONG_STRING;
      }
    }

    public TypeMap(Dictionary<int, Type> usertypemap) {
      int maximum = 0;
      foreach(int typecode in usertypemap.Keys) { UnluacAbort.Check();
        maximum = Math.Max(maximum, typecode);
      }
      types = new Type[maximum + 1];
      int user_nil = UNMAPPED;
      int user_boolean = UNMAPPED;
      int user_false = UNMAPPED;
      int user_true = UNMAPPED;
      int user_number = UNMAPPED;
      int user_float = UNMAPPED;
      int user_integer = UNMAPPED;
      int user_string = UNMAPPED;
      int user_short_string = UNMAPPED;
      int user_long_string = UNMAPPED;
      foreach(var entry in usertypemap) { UnluacAbort.Check();
        int typecode = entry.Key;
        Type type = entry.Value;
        types[typecode] = type;
        switch(type.ordinal) {
          case Type.O_NIL: user_nil = typecode; break;
          case Type.O_BOOLEAN: user_boolean = typecode; break;
          case Type.O_FALSE: user_false = typecode; break;
          case Type.O_TRUE: user_true = typecode; break;
          case Type.O_NUMBER: user_number = typecode; break;
          case Type.O_FLOAT: user_float = typecode; break;
          case Type.O_INTEGER: user_integer = typecode; break;
          case Type.O_STRING: user_string = typecode; break;
          case Type.O_SHORT_STRING: user_short_string = typecode; break;
          case Type.O_LONG_STRING: user_long_string = typecode; break;
        }
      }
      NIL = user_nil;
      BOOLEAN = user_boolean;
      FALSE = user_false;
      TRUE = user_true;
      NUMBER = user_number;
      FLOAT = user_float;
      INTEGER = user_integer;
      STRING = user_string;
      SHORT_STRING = user_short_string;
      LONG_STRING = user_long_string;
    }

    public int size() {
      return types.Length;
    }

    public Type get(int typecode) {
      if(typecode >= 0 && typecode < types.Length) {
        return types[typecode];
      } else {
        return null;
      }
    }
  }
}
