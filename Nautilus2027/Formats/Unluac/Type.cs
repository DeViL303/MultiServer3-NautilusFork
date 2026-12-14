// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  /// <summary>Java enum unluac.decompile.Type: static instances with ordinal and name() as in Java.</summary>
  public sealed class Type
  {
    public const int O_NIL = 0, O_BOOLEAN = 1, O_FALSE = 2, O_TRUE = 3, O_NUMBER = 4, O_FLOAT = 5, O_INTEGER = 6,
      O_STRING = 7, O_SHORT_STRING = 8, O_LONG_STRING = 9;

    public static readonly Type NIL = new Type("NIL", O_NIL, "nil");
    public static readonly Type BOOLEAN = new Type("BOOLEAN", O_BOOLEAN, "bool");
    public static readonly Type FALSE = new Type("FALSE", O_FALSE, "false");
    public static readonly Type TRUE = new Type("TRUE", O_TRUE, "true");
    public static readonly Type NUMBER = new Type("NUMBER", O_NUMBER, "number");
    public static readonly Type FLOAT = new Type("FLOAT", O_FLOAT, "float");
    public static readonly Type INTEGER = new Type("INTEGER", O_INTEGER, "integer");
    public static readonly Type STRING = new Type("STRING", O_STRING, "string");
    public static readonly Type SHORT_STRING = new Type("SHORT_STRING", O_SHORT_STRING, "short_string");
    public static readonly Type LONG_STRING = new Type("LONG_STRING", O_LONG_STRING, "long_string");

    private static readonly Type[] VALUES = { NIL, BOOLEAN, FALSE, TRUE, NUMBER, FLOAT, INTEGER, STRING, SHORT_STRING, LONG_STRING };
    private static Dictionary<string, Type> lookup = null;

    private readonly string constName;
    public readonly int ordinal;
    public readonly string name;

    private Type(string constName, int ordinal, string name) {
      this.constName = constName;
      this.ordinal = ordinal;
      this.name = name;
    }

    public static Type[] values() => (Type[]) VALUES.Clone();
    public override string ToString() => constName;

    private static void initialize_lookup() {
      if(lookup == null) {
        lookup = new Dictionary<string, Type>();
        foreach(Type type in VALUES) {
          lookup[type.name] = type;
        }
      }
    }

    public static Type get(string name) {
      initialize_lookup();
      return lookup.TryGetValue(name, out var t) ? t : null;
    }
  }
}
