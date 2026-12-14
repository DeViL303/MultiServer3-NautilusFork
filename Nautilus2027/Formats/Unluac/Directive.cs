// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  enum DirectiveType {
    HEADER,
    NEWFUNCTION,
    FUNCTION,
    INSTRUCTION,
  }

  /// <summary>Java enum unluac.assemble.Directive (only what the disassembler needs).</summary>
  public sealed class Directive
  {
    public static readonly Directive FORMAT = new Directive(".format", DirectiveType.HEADER, 1);
    public static readonly Directive ENDIANNESS = new Directive(".endianness", DirectiveType.HEADER, 1);
    public static readonly Directive INT_SIZE = new Directive(".int_size", DirectiveType.HEADER, 1);
    public static readonly Directive SIZE_T_SIZE = new Directive(".size_t_size", DirectiveType.HEADER, 1);
    public static readonly Directive INSTRUCTION_SIZE = new Directive(".instruction_size", DirectiveType.HEADER, 1);
    public static readonly Directive SIZE_OP = new Directive(".size_op", DirectiveType.HEADER, 1);
    public static readonly Directive SIZE_A = new Directive(".size_a", DirectiveType.HEADER, 1);
    public static readonly Directive SIZE_B = new Directive(".size_b", DirectiveType.HEADER, 1);
    public static readonly Directive SIZE_C = new Directive(".size_c", DirectiveType.HEADER, 1);
    public static readonly Directive NUMBER_FORMAT = new Directive(".number_format", DirectiveType.HEADER, 2);
    public static readonly Directive INTEGER_FORMAT = new Directive(".integer_format", DirectiveType.HEADER, 1);
    public static readonly Directive FLOAT_FORMAT = new Directive(".float_format", DirectiveType.HEADER, 1);
    public static readonly Directive TYPE = new Directive(".type", DirectiveType.HEADER, 2, true);
    public static readonly Directive OP = new Directive(".op", DirectiveType.HEADER, 2, true);
    public static readonly Directive FUNCTION = new Directive(".function", DirectiveType.NEWFUNCTION, 1);
    public static readonly Directive SOURCE = new Directive(".source", DirectiveType.FUNCTION, 1);
    public static readonly Directive LINEDEFINED = new Directive(".linedefined", DirectiveType.FUNCTION, 1);
    public static readonly Directive LASTLINEDEFINED = new Directive(".lastlinedefined", DirectiveType.FUNCTION, 1);
    public static readonly Directive NUMPARAMS = new Directive(".numparams", DirectiveType.FUNCTION, 1);
    public static readonly Directive IS_VARARG = new Directive(".is_vararg", DirectiveType.FUNCTION, 1);
    public static readonly Directive MAXSTACKSIZE = new Directive(".maxstacksize", DirectiveType.FUNCTION, 1);
    public static readonly Directive LABEL = new Directive(".label", DirectiveType.FUNCTION, 1);
    public static readonly Directive CONSTANT = new Directive(".constant", DirectiveType.FUNCTION, 2);
    public static readonly Directive LINE = new Directive(".line", DirectiveType.FUNCTION, 1);
    public static readonly Directive ABSLINEINFO = new Directive(".abslineinfo", DirectiveType.FUNCTION, 2);
    public static readonly Directive LOCAL = new Directive(".local", DirectiveType.FUNCTION, 3);
    public static readonly Directive UPVALUE = new Directive(".upvalue", DirectiveType.FUNCTION, 2);

    private Directive(string token, DirectiveType type, int argcount) : this(token, type, argcount, false) {
    }

    private Directive(string token, DirectiveType type, int argcount, bool repeatable) {
      this.token = token;
      this.type = type;
      this.repeatable = repeatable;
    }

    public readonly string token;
    internal readonly DirectiveType type;
    public readonly bool repeatable;

    public void disassemble(Output @out, BHeader chunk, LHeader header) {
      @out.print(this.token + "\t");
      if(this == FORMAT) @out.println(JavaUtil.Str(header.format));
      else if(this == ENDIANNESS) @out.println(header.endianness.ToString());
      else if(this == INT_SIZE) @out.println(JavaUtil.Str(header.integer.getSize()));
      else if(this == SIZE_T_SIZE) @out.println(JavaUtil.Str(header.sizeT.getSize()));
      else if(this == INSTRUCTION_SIZE) @out.println("4");
      else if(this == SIZE_OP) @out.println(JavaUtil.Str(header.extractor.op.size));
      else if(this == SIZE_A) @out.println(JavaUtil.Str(header.extractor.A.size));
      else if(this == SIZE_B) @out.println(JavaUtil.Str(header.extractor.B.size));
      else if(this == SIZE_C) @out.println(JavaUtil.Str(header.extractor.C.size));
      else if(this == NUMBER_FORMAT) @out.println((header.number.integral ? "integer" : "float") + "\t" + JavaUtil.Str(header.number.size));
      else if(this == INTEGER_FORMAT) @out.println(JavaUtil.Str(header.linteger.size));
      else if(this == FLOAT_FORMAT) @out.println(JavaUtil.Str(header.lfloat.size));
      else throw new InvalidOperationException();
    }

    public void disassemble(Output @out, BHeader chunk, LFunction function, int print_flags) {
      @out.print(this.token + "\t");
      if(this == SOURCE) @out.println(function.name.toPrintString(print_flags));
      else if(this == LINEDEFINED) @out.println(JavaUtil.Str(function.linedefined));
      else if(this == LASTLINEDEFINED) @out.println(JavaUtil.Str(function.lastlinedefined));
      else if(this == NUMPARAMS) @out.println(JavaUtil.Str(function.numParams));
      else if(this == IS_VARARG) @out.println(JavaUtil.Str(function.vararg));
      else if(this == MAXSTACKSIZE) @out.println(JavaUtil.Str(function.maximumStackSize));
      else throw new InvalidOperationException();
    }
  }
}
