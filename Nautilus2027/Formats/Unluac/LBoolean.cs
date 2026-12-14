// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class LBoolean : LObject
  {
    public static readonly LBoolean LTRUE = new LBoolean(true);
    public static readonly LBoolean LFALSE = new LBoolean(false);

    private readonly bool _value;

    private LBoolean(bool value) {
      this._value = value;
    }

    public bool value() {
      return _value;
    }

    public override string toPrintString(int flags) {
      return _value ? "true" : "false";
    }

    public override string ToString() => _value ? "true" : "false";

    public override bool Equals(object o) {
      return ReferenceEquals(this, o);
    }

    public override int GetHashCode() => base.GetHashCode();
  }
}
