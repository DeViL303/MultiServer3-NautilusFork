// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Configuration
  {
    public enum Mode {
      DECOMPILE,
      DISASSEMBLE,
      ASSEMBLE,
      HELP,
      VERSION,
    }

    public enum VariableMode {
      NODEBUG,
      DEFAULT,
      FINDER,
    }

    public bool rawstring;
    public Mode mode;
    public VariableMode variable;
    public bool strict_scope;
    public bool luaj;
    public string typemap;
    public string opmap;
    public string output;

    public Configuration() {
      rawstring = false;
      mode = Mode.DECOMPILE;
      variable = VariableMode.DEFAULT;
      strict_scope = false;
      luaj = false;
      opmap = null;
      output = null;
    }

    // As in the Java original, luaj and typemap are not copied.
    public Configuration(Configuration other) {
      rawstring = other.rawstring;
      mode = other.mode;
      variable = other.variable;
      strict_scope = other.strict_scope;
      opmap = other.opmap;
      output = other.output;
    }
  }
}
