// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  static class OpV
  {
    public const int LUA50 = 1;
    public const int LUA51 = 2;
    public const int LUA52 = 4;
    public const int LUA53 = 8;
    public const int LUA54 = 16;
  }

  /// <summary>Identifies each Op so code can switch on it (Java switches on the enum itself).</summary>
  public enum OpId
  {
    MOVE,
    LOADK,
    LOADBOOL,
    LOADNIL,
    GETUPVAL,
    GETGLOBAL,
    GETTABLE,
    SETGLOBAL,
    SETUPVAL,
    SETTABLE,
    NEWTABLE,
    SELF,
    ADD,
    SUB,
    MUL,
    DIV,
    MOD,
    POW,
    UNM,
    NOT,
    LEN,
    CONCAT,
    JMP,
    EQ,
    LT,
    LE,
    TEST,
    TESTSET,
    CALL,
    TAILCALL,
    RETURN,
    FORLOOP,
    FORPREP,
    TFORLOOP,
    SETLIST,
    CLOSE,
    CLOSURE,
    VARARG,
    JMP52,
    LOADNIL52,
    LOADKX,
    GETTABUP,
    SETTABUP,
    SETLIST52,
    TFORCALL,
    TFORLOOP52,
    EXTRAARG,
    NEWTABLE50,
    SETLIST50,
    SETLISTO,
    TFORPREP,
    TEST50,
    IDIV,
    BAND,
    BOR,
    BXOR,
    SHL,
    SHR,
    BNOT,
    LOADI,
    LOADF,
    LOADFALSE,
    LFALSESKIP,
    LOADTRUE,
    GETTABUP54,
    GETTABLE54,
    GETI,
    GETFIELD,
    SETTABUP54,
    SETTABLE54,
    SETI,
    SETFIELD,
    NEWTABLE54,
    SELF54,
    ADDI,
    ADDK,
    SUBK,
    MULK,
    MODK,
    POWK,
    DIVK,
    IDIVK,
    BANDK,
    BORK,
    BXORK,
    SHRI,
    SHLI,
    ADD54,
    SUB54,
    MUL54,
    MOD54,
    POW54,
    DIV54,
    IDIV54,
    BAND54,
    BOR54,
    BXOR54,
    SHL54,
    SHR54,
    MMBIN,
    MMBINI,
    MMBINK,
    CONCAT54,
    TBC,
    JMP54,
    EQ54,
    LT54,
    LE54,
    EQK,
    EQI,
    LTI,
    LEI,
    GTI,
    GEI,
    TEST54,
    TESTSET54,
    TAILCALL54,
    RETURN54,
    RETURN0,
    RETURN1,
    FORLOOP54,
    FORPREP54,
    TFORPREP54,
    TFORCALL54,
    TFORLOOP54,
    SETLIST54,
    VARARG54,
    VARARGPREP,
    EXTRABYTE,
    DEFAULT,
    DEFAULT54
  }

  /// <summary>Java enum unluac.decompile.Op: static instances with ordinal and name() as in Java.</summary>
  public sealed class Op
  {
    // must come before the instances: static initializers run in textual order
    private static readonly List<Op> VALUES = new List<Op>();

    public static readonly Op MOVE = new Op(OpId.MOVE, "move", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op LOADK = new Op(OpId.LOADK, "loadk", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BxK);
    public static readonly Op LOADBOOL = new Op(OpId.LOADBOOL, "loadbool", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op LOADNIL = new Op(OpId.LOADNIL, "loadnil", OpV.LUA50 | OpV.LUA51, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op GETUPVAL = new Op(OpId.GETUPVAL, "getupval", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BU);
    public static readonly Op GETGLOBAL = new Op(OpId.GETGLOBAL, "getglobal", OpV.LUA50 | OpV.LUA51, OperandFormat.AR, OperandFormat.BxK);
    public static readonly Op GETTABLE = new Op(OpId.GETTABLE, "gettable", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR, OperandFormat.CRK);
    public static readonly Op SETGLOBAL = new Op(OpId.SETGLOBAL, "setglobal", OpV.LUA50 | OpV.LUA51, OperandFormat.AR, OperandFormat.BxK);
    public static readonly Op SETUPVAL = new Op(OpId.SETUPVAL, "setupval", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BU);
    public static readonly Op SETTABLE = new Op(OpId.SETTABLE, "settable", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op NEWTABLE = new Op(OpId.NEWTABLE, "newtable", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op SELF = new Op(OpId.SELF, "self", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR, OperandFormat.CRK);
    public static readonly Op ADD = new Op(OpId.ADD, "add", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op SUB = new Op(OpId.SUB, "sub", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op MUL = new Op(OpId.MUL, "mul", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op DIV = new Op(OpId.DIV, "div", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op MOD = new Op(OpId.MOD, "mod", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op POW = new Op(OpId.POW, "pow", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op UNM = new Op(OpId.UNM, "unm", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op NOT = new Op(OpId.NOT, "not", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op LEN = new Op(OpId.LEN, "len", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op CONCAT = new Op(OpId.CONCAT, "concat", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op JMP = new Op(OpId.JMP, "jmp", OpV.LUA50 | OpV.LUA51, OperandFormat.sBxJ);
    public static readonly Op EQ = new Op(OpId.EQ, "eq", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.A, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op LT = new Op(OpId.LT, "lt", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.A, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op LE = new Op(OpId.LE, "le", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.A, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op TEST = new Op(OpId.TEST, "test", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.C);
    public static readonly Op TESTSET = new Op(OpId.TESTSET, "testset", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BR, OperandFormat.C);
    public static readonly Op CALL = new Op(OpId.CALL, "call", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op TAILCALL = new Op(OpId.TAILCALL, "tailcall", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B);
    public static readonly Op RETURN = new Op(OpId.RETURN, "return", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B);
    public static readonly Op FORLOOP = new Op(OpId.FORLOOP, "forloop", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.sBxJ);
    public static readonly Op FORPREP = new Op(OpId.FORPREP, "forprep", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.sBxJ);
    public static readonly Op TFORLOOP = new Op(OpId.TFORLOOP, "tforloop", OpV.LUA50 | OpV.LUA51, OperandFormat.AR, OperandFormat.C);
    public static readonly Op SETLIST = new Op(OpId.SETLIST, "setlist", OpV.LUA51, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op CLOSE = new Op(OpId.CLOSE, "close", OpV.LUA50 | OpV.LUA51 | OpV.LUA54, OperandFormat.AR);
    public static readonly Op CLOSURE = new Op(OpId.CLOSURE, "closure", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BxF);
    public static readonly Op VARARG = new Op(OpId.VARARG, "vararg", OpV.LUA51 | OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B);
    public static readonly Op JMP52 = new Op(OpId.JMP52, "jmp", OpV.LUA52 | OpV.LUA53, OperandFormat.A, OperandFormat.sBxJ);
    public static readonly Op LOADNIL52 = new Op(OpId.LOADNIL52, "loadnil", OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.B);
    public static readonly Op LOADKX = new Op(OpId.LOADKX, "loadkx", OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.AR);
    public static readonly Op GETTABUP = new Op(OpId.GETTABUP, "gettabup", OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.BU, OperandFormat.CRK);
    public static readonly Op SETTABUP = new Op(OpId.SETTABUP, "settabup", OpV.LUA52 | OpV.LUA53, OperandFormat.AU, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op SETLIST52 = new Op(OpId.SETLIST52, "setlist", OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op TFORCALL = new Op(OpId.TFORCALL, "tforcall", OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.C);
    public static readonly Op TFORLOOP52 = new Op(OpId.TFORLOOP52, "tforloop", OpV.LUA52 | OpV.LUA53, OperandFormat.AR, OperandFormat.sBxJ);
    public static readonly Op EXTRAARG = new Op(OpId.EXTRAARG, "extraarg", OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.Ax);
    public static readonly Op NEWTABLE50 = new Op(OpId.NEWTABLE50, "newtable", OpV.LUA50, OperandFormat.AR, OperandFormat.B, OperandFormat.C);
    public static readonly Op SETLIST50 = new Op(OpId.SETLIST50, "setlist", OpV.LUA50, OperandFormat.AR, OperandFormat.Bx);
    public static readonly Op SETLISTO = new Op(OpId.SETLISTO, "setlisto", OpV.LUA50, OperandFormat.AR, OperandFormat.Bx);
    public static readonly Op TFORPREP = new Op(OpId.TFORPREP, "tforprep", OpV.LUA50, OperandFormat.AR, OperandFormat.sBxJ);
    public static readonly Op TEST50 = new Op(OpId.TEST50, "test", OpV.LUA50, OperandFormat.AR, OperandFormat.BR, OperandFormat.C);
    public static readonly Op IDIV = new Op(OpId.IDIV, "idiv", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op BAND = new Op(OpId.BAND, "band", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op BOR = new Op(OpId.BOR, "bor", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op BXOR = new Op(OpId.BXOR, "bxor", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op SHL = new Op(OpId.SHL, "shl", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op SHR = new Op(OpId.SHR, "shr", OpV.LUA53, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op BNOT = new Op(OpId.BNOT, "bnot", OpV.LUA53 | OpV.LUA54, OperandFormat.AR, OperandFormat.BR);
    public static readonly Op LOADI = new Op(OpId.LOADI, "loadi", OpV.LUA54, OperandFormat.AR, OperandFormat.sBxI);
    public static readonly Op LOADF = new Op(OpId.LOADF, "loadf", OpV.LUA54, OperandFormat.AR, OperandFormat.sBxF);
    public static readonly Op LOADFALSE = new Op(OpId.LOADFALSE, "loadfalse", OpV.LUA54, OperandFormat.AR);
    public static readonly Op LFALSESKIP = new Op(OpId.LFALSESKIP, "lfalseskip", OpV.LUA54, OperandFormat.AR);
    public static readonly Op LOADTRUE = new Op(OpId.LOADTRUE, "loadtrue", OpV.LUA54, OperandFormat.AR);
    public static readonly Op GETTABUP54 = new Op(OpId.GETTABUP54, "gettabup", OpV.LUA54, OperandFormat.AR, OperandFormat.BU, OperandFormat.CKS);
    public static readonly Op GETTABLE54 = new Op(OpId.GETTABLE54, "gettable", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op GETI = new Op(OpId.GETI, "geti", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CI);
    public static readonly Op GETFIELD = new Op(OpId.GETFIELD, "getfield", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CKS);
    public static readonly Op SETTABUP54 = new Op(OpId.SETTABUP54, "settabup", OpV.LUA54, OperandFormat.AU, OperandFormat.BK, OperandFormat.CRK54);
    public static readonly Op SETTABLE54 = new Op(OpId.SETTABLE54, "settable", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CRK54);
    public static readonly Op SETI = new Op(OpId.SETI, "seti", OpV.LUA54, OperandFormat.AR, OperandFormat.BI, OperandFormat.CRK54);
    public static readonly Op SETFIELD = new Op(OpId.SETFIELD, "setfield", OpV.LUA54, OperandFormat.AR, OperandFormat.BKS, OperandFormat.CRK54);
    public static readonly Op NEWTABLE54 = new Op(OpId.NEWTABLE54, "newtable", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op SELF54 = new Op(OpId.SELF54, "self", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CRK54);
    public static readonly Op ADDI = new Op(OpId.ADDI, "addi", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CsI);
    public static readonly Op ADDK = new Op(OpId.ADDK, "addk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op SUBK = new Op(OpId.SUBK, "subk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op MULK = new Op(OpId.MULK, "mulk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op MODK = new Op(OpId.MODK, "modk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op POWK = new Op(OpId.POWK, "powk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op DIVK = new Op(OpId.DIVK, "divk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op IDIVK = new Op(OpId.IDIVK, "idivk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CK);
    public static readonly Op BANDK = new Op(OpId.BANDK, "bandk", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CKI);
    public static readonly Op BORK = new Op(OpId.BORK, "bork", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CKI);
    public static readonly Op BXORK = new Op(OpId.BXORK, "bxork", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CKI);
    public static readonly Op SHRI = new Op(OpId.SHRI, "shri", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CsI);
    public static readonly Op SHLI = new Op(OpId.SHLI, "shli", OpV.LUA54, OperandFormat.AR, OperandFormat.CsI, OperandFormat.BR);
    public static readonly Op ADD54 = new Op(OpId.ADD54, "add", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op SUB54 = new Op(OpId.SUB54, "sub", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op MUL54 = new Op(OpId.MUL54, "mul", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op MOD54 = new Op(OpId.MOD54, "mod", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op POW54 = new Op(OpId.POW54, "pow", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op DIV54 = new Op(OpId.DIV54, "div", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op IDIV54 = new Op(OpId.IDIV54, "idiv", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op BAND54 = new Op(OpId.BAND54, "band", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op BOR54 = new Op(OpId.BOR54, "bor", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op BXOR54 = new Op(OpId.BXOR54, "bxor", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op SHL54 = new Op(OpId.SHL54, "shl", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op SHR54 = new Op(OpId.SHR54, "shr", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.CR);
    public static readonly Op MMBIN = new Op(OpId.MMBIN, "mmbin", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.C);
    public static readonly Op MMBINI = new Op(OpId.MMBINI, "mmbini", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.C, OperandFormat.k);
    public static readonly Op MMBINK = new Op(OpId.MMBINK, "mmbink", OpV.LUA54, OperandFormat.AR, OperandFormat.BK, OperandFormat.C, OperandFormat.k);
    public static readonly Op CONCAT54 = new Op(OpId.CONCAT54, "concat", OpV.LUA54, OperandFormat.AR, OperandFormat.B);
    public static readonly Op TBC = new Op(OpId.TBC, "tbc", OpV.LUA54, OperandFormat.AR);
    public static readonly Op JMP54 = new Op(OpId.JMP54, "jmp", OpV.LUA54, OperandFormat.sJ);
    public static readonly Op EQ54 = new Op(OpId.EQ54, "eq", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.k, OperandFormat.C);
    public static readonly Op LT54 = new Op(OpId.LT54, "lt", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.k, OperandFormat.C);
    public static readonly Op LE54 = new Op(OpId.LE54, "le", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.k, OperandFormat.C);
    public static readonly Op EQK = new Op(OpId.EQK, "eqk", OpV.LUA54, OperandFormat.AR, OperandFormat.BK, OperandFormat.k, OperandFormat.C);
    public static readonly Op EQI = new Op(OpId.EQI, "eqi", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.k, OperandFormat.C);
    public static readonly Op LTI = new Op(OpId.LTI, "lti", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.k, OperandFormat.C);
    public static readonly Op LEI = new Op(OpId.LEI, "lei", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.k, OperandFormat.C);
    public static readonly Op GTI = new Op(OpId.GTI, "gti", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.k, OperandFormat.C);
    public static readonly Op GEI = new Op(OpId.GEI, "gei", OpV.LUA54, OperandFormat.AR, OperandFormat.BsI, OperandFormat.k, OperandFormat.C);
    public static readonly Op TEST54 = new Op(OpId.TEST54, "test", OpV.LUA54, OperandFormat.AR, OperandFormat.k);
    public static readonly Op TESTSET54 = new Op(OpId.TESTSET54, "testset", OpV.LUA54, OperandFormat.AR, OperandFormat.BR, OperandFormat.k);
    public static readonly Op TAILCALL54 = new Op(OpId.TAILCALL54, "tailcall", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op RETURN54 = new Op(OpId.RETURN54, "return", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op RETURN0 = new Op(OpId.RETURN0, "return0", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op RETURN1 = new Op(OpId.RETURN1, "return1", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op FORLOOP54 = new Op(OpId.FORLOOP54, "forloop", OpV.LUA54, OperandFormat.AR, OperandFormat.BxJn);
    public static readonly Op FORPREP54 = new Op(OpId.FORPREP54, "forprep", OpV.LUA54, OperandFormat.AR, OperandFormat.BxJ);
    public static readonly Op TFORPREP54 = new Op(OpId.TFORPREP54, "tforprep", OpV.LUA54, OperandFormat.AR, OperandFormat.BxJ);
    public static readonly Op TFORCALL54 = new Op(OpId.TFORCALL54, "tforcall", OpV.LUA54, OperandFormat.AR, OperandFormat.C);
    public static readonly Op TFORLOOP54 = new Op(OpId.TFORLOOP54, "tforloop", OpV.LUA54, OperandFormat.AR, OperandFormat.BxJn);
    public static readonly Op SETLIST54 = new Op(OpId.SETLIST54, "setlist", OpV.LUA54, OperandFormat.AR, OperandFormat.B, OperandFormat.C, OperandFormat.k);
    public static readonly Op VARARG54 = new Op(OpId.VARARG54, "vararg", OpV.LUA54, OperandFormat.AR, OperandFormat.C);
    public static readonly Op VARARGPREP = new Op(OpId.VARARGPREP, "varargprep", OpV.LUA54, OperandFormat.A);
    public static readonly Op EXTRABYTE = new Op(OpId.EXTRABYTE, "extrabyte", OpV.LUA50 | OpV.LUA51 | OpV.LUA52 | OpV.LUA53 | OpV.LUA54, OperandFormat.x);
    public static readonly Op DEFAULT = new Op(OpId.DEFAULT, "default", 0, OperandFormat.AR, OperandFormat.BRK, OperandFormat.CRK);
    public static readonly Op DEFAULT54 = new Op(OpId.DEFAULT54, "default", 0, OperandFormat.AR, OperandFormat.BR, OperandFormat.C, OperandFormat.k);


    public readonly OpId id;
    public readonly string name;
    public readonly int versions;
    public readonly OperandFormat[] operands;

    private Op(OpId id, string name, int versions, params OperandFormat[] operands) {
      this.id = id;
      this.name = name;
      this.versions = versions;
      this.operands = operands;
      VALUES.Add(this);
    }

    public int ordinal => (int) id;
    public string name_() => id.ToString();          // Java Op.name()
    public override string ToString() => id.ToString();
    public static Op[] values() => VALUES.ToArray();

    /**
     * SETLIST sometimes uses an extra byte without tagging it.
     * This means that the value in the extra byte can be detected as any other opcode unless it is recognized.
     */
    public bool hasExtraByte(int codepoint, CodeExtract ex) {
      if(this == Op.SETLIST) {
        return ex.C.extract(codepoint) == 0;
      } else {
        return false;
      }
    }

    public int jumpField(int codepoint, CodeExtract ex) {
      switch(id) {
        case OpId.FORPREP54:
        case OpId.TFORPREP54:
          return ex.Bx.extract(codepoint);
        case OpId.FORLOOP54:
        case OpId.TFORLOOP54:
          return -ex.Bx.extract(codepoint);
        case OpId.JMP:
        case OpId.FORLOOP:
        case OpId.FORPREP:
        case OpId.JMP52:
        case OpId.TFORLOOP52:
        case OpId.TFORPREP:
          return ex.sBx.extract(codepoint);
        case OpId.JMP54:
          return ex.sJ.extract(codepoint);
        default:
          throw new InvalidOperationException();
      }
    }

    /**
     * Returns the target register of the instruction at the given
     * line or -1 if the instruction does not have a unique target.
     */
  public int target(int codepoint, CodeExtract ex) {
      switch(id) {
        case OpId.MOVE:
        case OpId.LOADI: case OpId.LOADF: case OpId.LOADK: case OpId.LOADKX:
        case OpId.LOADBOOL: case OpId.LOADFALSE: case OpId.LFALSESKIP: case OpId.LOADTRUE:
        case OpId.GETUPVAL:
        case OpId.GETTABUP: case OpId.GETTABUP54:
        case OpId.GETGLOBAL:
        case OpId.GETTABLE: case OpId.GETTABLE54: case OpId.GETI: case OpId.GETFIELD:
        case OpId.NEWTABLE50: case OpId.NEWTABLE: case OpId.NEWTABLE54:
        case OpId.ADD: case OpId.SUB: case OpId.MUL: case OpId.DIV: case OpId.IDIV: case OpId.MOD: case OpId.POW: case OpId.BAND: case OpId.BOR: case OpId.BXOR: case OpId.SHL: case OpId.SHR:
        case OpId.ADD54: case OpId.SUB54: case OpId.MUL54: case OpId.DIV54: case OpId.IDIV54: case OpId.MOD54: case OpId.POW54: case OpId.BAND54: case OpId.BOR54: case OpId.BXOR54: case OpId.SHL54: case OpId.SHR54:
        case OpId.ADDK: case OpId.SUBK: case OpId.MULK: case OpId.DIVK: case OpId.IDIVK: case OpId.MODK: case OpId.POWK: case OpId.BANDK: case OpId.BORK: case OpId.BXORK:
        case OpId.ADDI: case OpId.SHLI: case OpId.SHRI:
        case OpId.UNM: case OpId.NOT: case OpId.LEN: case OpId.BNOT:
        case OpId.CONCAT: case OpId.CONCAT54:
        case OpId.CLOSURE:
        case OpId.TEST50: case OpId.TESTSET: case OpId.TESTSET54:
          return ex.A.extract(codepoint);
        case OpId.MMBIN: case OpId.MMBINI: case OpId.MMBINK:
          return -1; // depends on previous instruction
        case OpId.LOADNIL:
          if(ex.A.extract(codepoint) == ex.B.extract(codepoint)) {
            return ex.A.extract(codepoint);
          } else {
            return -1;
          }
        case OpId.LOADNIL52:
          if(ex.B.extract(codepoint) == 0) {
            return ex.A.extract(codepoint);
          } else {
            return -1;
          }
        case OpId.SETGLOBAL:
        case OpId.SETUPVAL:
        case OpId.SETTABUP: case OpId.SETTABUP54:
        case OpId.SETTABLE: case OpId.SETTABLE54: case OpId.SETI: case OpId.SETFIELD:
        case OpId.JMP: case OpId.JMP52: case OpId.JMP54:
        case OpId.TAILCALL: case OpId.TAILCALL54:
        case OpId.RETURN: case OpId.RETURN54: case OpId.RETURN0: case OpId.RETURN1:
        case OpId.FORLOOP: case OpId.FORLOOP54:
        case OpId.FORPREP: case OpId.FORPREP54:
        case OpId.TFORPREP: case OpId.TFORPREP54:
        case OpId.TFORCALL: case OpId.TFORCALL54:
        case OpId.TFORLOOP: case OpId.TFORLOOP52: case OpId.TFORLOOP54:
        case OpId.TBC:
        case OpId.CLOSE:
        case OpId.EXTRAARG:
        case OpId.SELF: case OpId.SELF54:
        case OpId.EQ: case OpId.LT: case OpId.LE:
        case OpId.EQ54: case OpId.LT54: case OpId.LE54:
        case OpId.EQK: case OpId.EQI: case OpId.LTI: case OpId.LEI: case OpId.GTI: case OpId.GEI:
        case OpId.TEST: case OpId.TEST54:
        case OpId.SETLIST50: case OpId.SETLISTO: case OpId.SETLIST: case OpId.SETLIST52: case OpId.SETLIST54:
        case OpId.VARARGPREP:
          return -1;
        case OpId.CALL: {
          int a = ex.A.extract(codepoint);
          int c = ex.C.extract(codepoint);
          if(c == 1 || c == 2) {
            return a;
          } else {
            return -1; 
          }
        }
        case OpId.VARARG: {
          int a = ex.A.extract(codepoint);
          int b = ex.B.extract(codepoint);
          if(b == 1 || b == 2) {
            return a;
          } else {
            return -1;
          }
        }
        case OpId.VARARG54: {
          int a = ex.A.extract(codepoint);
          int c = ex.C.extract(codepoint);
          if(c == 1 || c == 2) {
            return a;
          } else {
            return -1;
          }
        }
        case OpId.EXTRABYTE:
          return -1;
        case OpId.DEFAULT:
        case OpId.DEFAULT54:
          throw new InvalidOperationException();
      }
      throw new InvalidOperationException(this.name_());
    }

    private static string fixedOperand(int field) {
      return JavaUtil.Str(field);
    }

    private static string registerOperand(int field) {
      return "r" + JavaUtil.Str(field);
    }

    private static string upvalueOperand(int field) {
      return "u" + JavaUtil.Str(field);
    }

    private static string constantOperand(int field) {
      return "k" + JavaUtil.Str(field);
    }

    private static string functionOperand(int field) {
      return "f" + JavaUtil.Str(field);
    }

    public bool hasJump() {
      for(int i = 0; i < operands.Length; ++i) { UnluacAbort.Check();
        OperandFormat.Format format = operands[i].format;
        if(format == OperandFormat.Format.JUMP || format == OperandFormat.Format.JUMP_NEGATIVE) {
          return true;
        }
      }
      return false;
    }

    public string codePointToString(int flags, LFunction function, int codepoint, CodeExtract ex, string label, bool upvalue) {
      return toStringHelper(flags, function, name, operands, codepoint, ex, label, upvalue);
    }

    public static string defaultToString(int flags, LFunction function, int codepoint, Version version, CodeExtract ex, bool upvalue) {
      return toStringHelper(flags, function, "op" + ex.op.extract(codepoint).ToString("D2", System.Globalization.CultureInfo.InvariantCulture), version.getDefaultOp().operands, codepoint, ex, null, upvalue);
    }

    private static string toStringHelper(int flags, LFunction function, string name, OperandFormat[] operands, int codepoint, CodeExtract ex, string label, bool upvalue) {
      int constant = -1;
      int width = 10;
      StringBuilder b = new StringBuilder();
      b.Append(name);
      for(int i = 0; i < width - name.Length; i++) { UnluacAbort.Check();
        b.Append(' ');
      }
      string[] parameters = new string[operands.Length];
      for(int i = 0; i < operands.Length; ++i) { UnluacAbort.Check();
        CodeExtract.Field field;
        switch(operands[i].field) {
        case OperandFormat.Field.A: field = ex.A; break;
        case OperandFormat.Field.B: field = ex.B; break;
        case OperandFormat.Field.C: field = ex.C; break;
        case OperandFormat.Field.k: field = ex.k; break;
        case OperandFormat.Field.Ax: field = ex.Ax; break;
        case OperandFormat.Field.sJ: field = ex.sJ; break;
        case OperandFormat.Field.Bx: field = ex.Bx; break;
        case OperandFormat.Field.sBx: field = ex.sBx; break;
        case OperandFormat.Field.x: field = ex.x; break;
        default: throw new InvalidOperationException();
        }
        int x = field.extract(codepoint);
        switch(operands[i].format) {
        case OperandFormat.Format.IMMEDIATE_INTEGER:
        case OperandFormat.Format.IMMEDIATE_FLOAT:
        case OperandFormat.Format.RAW: parameters[i] = fixedOperand(x); break;
        case OperandFormat.Format.IMMEDIATE_SIGNED_INTEGER: parameters[i] = fixedOperand(x - field.max() / 2); break;
        case OperandFormat.Format.REGISTER: parameters[i] = registerOperand(x); break;
        case OperandFormat.Format.UPVALUE: parameters[i] = upvalueOperand(x); break;
        case OperandFormat.Format.REGISTER_K:
          if(ex.is_k(x)) {
            constant = ex.get_k(x);
            parameters[i] = constantOperand(constant);
          } else {
            parameters[i] = registerOperand(x);
          }
          break;
        case OperandFormat.Format.REGISTER_K54:
          if(ex.k.extract(codepoint) != 0) {
            constant = x;
            parameters[i] = constantOperand(x);
          } else {
            parameters[i] = registerOperand(x);
          }
          break;
        case OperandFormat.Format.CONSTANT:
        case OperandFormat.Format.CONSTANT_INTEGER:
        case OperandFormat.Format.CONSTANT_STRING:
          constant = x;
          parameters[i] = constantOperand(x);
          break;
        case OperandFormat.Format.FUNCTION: parameters[i] = functionOperand(x); break;
        case OperandFormat.Format.JUMP:
          if(label != null) {
            parameters[i] = label;
          } else {
            parameters[i] = fixedOperand(x + operands[i].offset);
          }
          break;
        case OperandFormat.Format.JUMP_NEGATIVE:
          if(label != null) {
            parameters[i] = label;
          } else {
            parameters[i] = fixedOperand(-x);
          }
          break;
        default:
          throw new InvalidOperationException();
        }
      }
      foreach(string parameter in parameters) { UnluacAbort.Check();
        b.Append(' ');
        for(int i = 0; i < 5 - parameter.Length; i++) { UnluacAbort.Check();
          b.Append(' ');
        }
        b.Append(parameter);
      }
      if(upvalue) {
        b.Append(" ; upvalue declaration");
      } else if(function != null && constant >= 0) {
        b.Append(" ; ");
        b.Append(constantOperand(constant));
        if(constant < function.constants.Length) {
          b.Append(" = ");
          b.Append(function.constants[constant].toPrintString(flags | PrintFlag.SHORT));
        } else {
          b.Append(" out of range");
        }
      }
      return b.ToString();
    }
  }
}
