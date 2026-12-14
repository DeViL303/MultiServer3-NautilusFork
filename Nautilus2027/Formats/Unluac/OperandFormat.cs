// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  /// <summary>Java enum unluac.decompile.OperandFormat.</summary>
  public sealed class OperandFormat
  {
    public enum Field {
      A,
      B,
      C,
      k,
      Ax,
      sJ,
      Bx,
      sBx,
      x,
    }

    public enum Format {
      RAW,
      REGISTER,
      UPVALUE,
      REGISTER_K,
      REGISTER_K54,
      CONSTANT,
      CONSTANT_INTEGER,
      CONSTANT_STRING,
      FUNCTION,
      IMMEDIATE_INTEGER,
      IMMEDIATE_SIGNED_INTEGER,
      IMMEDIATE_FLOAT,
      JUMP,
      JUMP_NEGATIVE,
    }

    public static readonly OperandFormat A = new OperandFormat(Field.A, Format.RAW, 0);
    public static readonly OperandFormat AR = new OperandFormat(Field.A, Format.REGISTER, 0);
    public static readonly OperandFormat AU = new OperandFormat(Field.A, Format.UPVALUE, 0);
    public static readonly OperandFormat B = new OperandFormat(Field.B, Format.RAW, 0);
    public static readonly OperandFormat BR = new OperandFormat(Field.B, Format.REGISTER, 0);
    public static readonly OperandFormat BRK = new OperandFormat(Field.B, Format.REGISTER_K, 0);
    public static readonly OperandFormat BK = new OperandFormat(Field.B, Format.CONSTANT, 0);
    public static readonly OperandFormat BKS = new OperandFormat(Field.B, Format.CONSTANT_STRING, 0);
    public static readonly OperandFormat BI = new OperandFormat(Field.B, Format.IMMEDIATE_INTEGER, 0);
    public static readonly OperandFormat BsI = new OperandFormat(Field.B, Format.IMMEDIATE_SIGNED_INTEGER, 0);
    public static readonly OperandFormat BU = new OperandFormat(Field.B, Format.UPVALUE, 0);
    public static readonly OperandFormat C = new OperandFormat(Field.C, Format.RAW, 0);
    public static readonly OperandFormat CR = new OperandFormat(Field.C, Format.REGISTER, 0);
    public static readonly OperandFormat CRK = new OperandFormat(Field.C, Format.REGISTER_K, 0);
    public static readonly OperandFormat CRK54 = new OperandFormat(Field.C, Format.REGISTER_K54, 0);
    public static readonly OperandFormat CK = new OperandFormat(Field.C, Format.CONSTANT, 0);
    public static readonly OperandFormat CKI = new OperandFormat(Field.C, Format.CONSTANT_INTEGER, 0);
    public static readonly OperandFormat CKS = new OperandFormat(Field.C, Format.CONSTANT_STRING, 0);
    public static readonly OperandFormat CI = new OperandFormat(Field.C, Format.IMMEDIATE_INTEGER, 0);
    public static readonly OperandFormat CsI = new OperandFormat(Field.C, Format.IMMEDIATE_SIGNED_INTEGER, 0);
    public static readonly OperandFormat k = new OperandFormat(Field.k, Format.RAW, 0);
    public static readonly OperandFormat Ax = new OperandFormat(Field.Ax, Format.RAW, 0);
    public static readonly OperandFormat sJ = new OperandFormat(Field.sJ, Format.JUMP, 0);
    public static readonly OperandFormat Bx = new OperandFormat(Field.Bx, Format.RAW, 0);
    public static readonly OperandFormat BxK = new OperandFormat(Field.Bx, Format.CONSTANT, 0);
    public static readonly OperandFormat BxJ = new OperandFormat(Field.Bx, Format.JUMP, 0);
    public static readonly OperandFormat BxJ1 = new OperandFormat(Field.Bx, Format.JUMP, 1);
    public static readonly OperandFormat BxJn = new OperandFormat(Field.Bx, Format.JUMP_NEGATIVE, 0);
    public static readonly OperandFormat BxF = new OperandFormat(Field.Bx, Format.FUNCTION, 0);
    public static readonly OperandFormat sBxJ = new OperandFormat(Field.sBx, Format.JUMP, 0);
    public static readonly OperandFormat sBxI = new OperandFormat(Field.sBx, Format.IMMEDIATE_INTEGER, 0);
    public static readonly OperandFormat sBxF = new OperandFormat(Field.sBx, Format.IMMEDIATE_FLOAT, 0);
    public static readonly OperandFormat x = new OperandFormat(Field.x, Format.RAW, 0);

    public readonly Field field;
    public readonly Format format;
    public readonly int offset;

    private OperandFormat(Field field, Format format, int offset) {
      this.field = field;
      this.format = format;
      this.offset = offset;
    }
  }
}
