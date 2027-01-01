// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class Decompiler {
  
    public LFunction function;
    public Code code;
    public Declaration[] declList;
  
    private int registers;
    private int length;
    private Upvalues upvalues;
  
    private Function f;
    private LFunction[] functions;  
    private int @params;
    private int vararg;
  
    public class State {
      internal Registers r;
      internal byte[] flags;
      internal Block outer;
    }
  
    /// <summary>Java enum Decompiler.Flag: bit = 1 &lt;&lt; ordinal.</summary>
    public sealed class Flag {
      public static readonly Flag SKIP = new Flag(0);
      public static readonly Flag LABELS = new Flag(1);

      public readonly int bit;

      private Flag(int ordinal) {
        bit = 1 << ordinal;
      }
    }
  
    public Decompiler(LFunction function) : this(function, null, -1) {
    }
  
    public Decompiler(LFunction function, Declaration[] parentDecls, int line) {
      this.f = new Function(function);
      this.function = function;
      registers = function.maximumStackSize;
      length = function.code.Length;
      code = new Code(function);
      if(function.stripped || getConfiguration().variable == Configuration.VariableMode.NODEBUG) {
        if(getConfiguration().variable == Configuration.VariableMode.FINDER) {
          declList = VariableFinder.process(this, function.numParams, function.maximumStackSize);
        } else {
          declList = new Declaration[function.maximumStackSize];
          int scopeEnd = length + function.header.version.outerblockscopeadjustment.get().Value;
          int i;
          for(i = 0; i < Math.Min(function.numParams, function.maximumStackSize); i++) { UnluacAbort.Check();
            declList[i] = new Declaration("A" + i + "_" + function.level, 0, scopeEnd);
          }
          if(getVersion().varargtype.get() != Version.VarArgType.ELLIPSIS && (function.vararg & 1) != 0 && i < function.maximumStackSize) {
            declList[i++] = new Declaration("arg", 0, scopeEnd);
          }
          for(; i < function.maximumStackSize; i++) { UnluacAbort.Check();
            declList[i] = new Declaration("L" + i + "_" + function.level, 0, scopeEnd);
          }
        }
      } else if(function.locals.Length >= function.numParams) {
        declList = new Declaration[function.locals.Length];
        for(int i = 0; i < declList.Length; i++) { UnluacAbort.Check();
          declList[i] = new Declaration(function.locals[i], code);
        }
      } else {
        declList = new Declaration[function.numParams];
        for(int i = 0; i < declList.Length; i++) { UnluacAbort.Check();
          declList[i] = new Declaration("_ARG_" + i + "_", 0, length - 1);
        }
      }
      upvalues = new Upvalues(function, parentDecls, line);
      functions = function.functions;
      @params = function.numParams;
      vararg = function.vararg;
    }
  
    public virtual Configuration getConfiguration() {
      return function.header.config;
    }
  
    public virtual Version getVersion() {
      return function.header.version;
    }
  
    public virtual bool getNoDebug() {
      return function.header.config.variable == Configuration.VariableMode.NODEBUG || 
          function.stripped && function.header.config.variable == Configuration.VariableMode.DEFAULT;
    }
  
    public virtual State decompile() {
      State state = new State();
      state.r = new Registers(registers, length, declList, f, getNoDebug());
      ControlFlowHandler.Result result = ControlFlowHandler.process(this, state.r);
      List<Block> blocks = result.blocks;
      state.outer = blocks[0];
      findScopedInitialDeclares(blocks);
      state.flags = new byte[code.Length + 1];
      for(int i = 1; i <= code.Length; i++) { UnluacAbort.Check();
        if(result.labels[i]) state.flags[i] |= (byte) Flag.LABELS.bit;
      }
      processSequence(state, blocks, 1, code.Length);
      foreach(Block block in blocks) { UnluacAbort.Check();
        block.resolve(state.r);
      }
      handleUnusedConstants(state.outer);
      return state;
    }
  
    public virtual void print(State state) {
      print(state, new Output());
    }
  
    public virtual void print(State state, OutputProvider @out) {
      print(state, new Output(@out));
    }
  
    public virtual void print(State state, Output @out) {
      handleInitialDeclares(@out);
      state.outer.print(this, @out);
    }
  
    private void handleUnusedConstants(Block outer) {
      HashSet<int> unusedConstants = new HashSet<int>(function.constants.Length);
      int nextConstant1 = 0;
      outer.walk(new LambdaWalker(null, expression => {
        if(expression.isConstant()) {
          int index = expression.getConstantIndex();
          if(index >= 0) {
            while(index > nextConstant1) { UnluacAbort.Check();
              unusedConstants.Add(nextConstant1++);
            }
            if(index == nextConstant1) {
              nextConstant1++;
            }
          }
        }
      }));
      int nextConstant2 = 0;
      outer.walk(new LambdaWalker(statement => {
        if(unusedConstants.Contains(nextConstant2)) {
          if(statement.useConstant(f, nextConstant2)) {
            nextConstant2++;
          }
        }
      }, expression => {
        if(expression.isConstant()) {
          int index = expression.getConstantIndex();
          if(index >= nextConstant2) {
            nextConstant2 = index + 1;
          }
        }
      }));
    }
  
    // Nautilus: a local declared by the very first statement inside "do ... end" (so with no LOADNIL, its scope starting at
    // pc 0) belongs inside that block; declaring it at the top of the function would keep it alive to the end.
    private Dictionary<Block, List<Declaration>> scopedInitDecls = new Dictionary<Block, List<Declaration>>();

    private int initialDeclareCount() {
      int n = @params;
      switch(getVersion().varargtype.get()) {
      case Version.VarArgType.ARG:
      case Version.VarArgType.HYBRID:
        n += vararg & 1;
        break;
      }
      return n;
    }

    private void findScopedInitialDeclares(List<Block> blocks) {
      if(Environment.GetEnvironmentVariable("UNLUAC_NO_SCOPEDINIT") == "1") return;
      for(int i = initialDeclareCount(); i < declList.Length; i++) { UnluacAbort.Check();
        Declaration decl = declList[i];
        if(decl.begin != 0 || decl.forLoop || decl.forLoopExplicit) continue;
        Block best = null;
        foreach(Block block in blocks) { UnluacAbort.Check();
          if(block is DoEndBlock && block.begin <= 1 && block.scopeEnd() == decl.end && (best == null || best.contains(block))) best = block;
        }
        if(best == null) continue;
        if(!scopedInitDecls.TryGetValue(best, out var list)) scopedInitDecls[best] = list = new List<Declaration>();
        list.Add(decl);
      }
    }

    private bool isScopedInitialDeclare(Declaration decl) {
      foreach(var list in scopedInitDecls.Values) if(list.Contains(decl)) return true;
      return false;
    }

    private void handleInitialDeclares(Output @out) {
      List<Declaration> initdecls = new List<Declaration>(declList.Length);
      int initdeclcount = @params;
      switch(getVersion().varargtype.get()) {
      case Version.VarArgType.ARG:
      case Version.VarArgType.HYBRID:
        initdeclcount += vararg & 1;
        break;
      case Version.VarArgType.ELLIPSIS:
        break;
      }
      for(int i = initdeclcount; i < declList.Length; i++) { UnluacAbort.Check();
        if(declList[i].begin == 0 && !isScopedInitialDeclare(declList[i])) {
          initdecls.Add(declList[i]);
        }
      }
      if(initdecls.Count > 0) {
        @out.print("local ");
        @out.print(initdecls[0].name);
        for(int i = 1; i < initdecls.Count; i++) { UnluacAbort.Check();
          @out.print(", ");
          @out.print(initdecls[i].name);
        }
        @out.println();
      }
    }
  
    private int fb2int50(int fb) {
      return (fb & 7) << (fb >> 3);
    }
  
    private int fb2int(int fb) {
      int exponent = (fb >> 3) & 0x1f;
      if(exponent == 0) {
        return fb;
      } else {
        return ((fb & 7) + 8) << (exponent - 1);
      }
    }
  
    /**
     * Decodes values from the Lua TMS enumeration used for the MMBIN family of operations.
     */
    private Expression.BinaryOperation decodeBinOp(int tm) {
      switch(tm) {
      case 6: return Expression.BinaryOperation.ADD;
      case 7: return Expression.BinaryOperation.SUB;
      case 8: return Expression.BinaryOperation.MUL;
      case 9: return Expression.BinaryOperation.MOD;
      case 10: return Expression.BinaryOperation.POW;
      case 11: return Expression.BinaryOperation.DIV;
      case 12: return Expression.BinaryOperation.IDIV;
      case 13: return Expression.BinaryOperation.BAND;
      case 14: return Expression.BinaryOperation.BOR;
      case 15: return Expression.BinaryOperation.BXOR;
      case 16: return Expression.BinaryOperation.SHL;
      case 17: return Expression.BinaryOperation.SHR;
      default: throw new InvalidOperationException();
      }
    }
  
    private void handle50BinOp(List<Operation> operations, State state, int line, Expression.BinaryOperation op) {
      operations.Add(new RegisterSet(line, code.A(line), Expression.make(op, state.r.getKExpression(code.B(line), line), state.r.getKExpression(code.C(line), line))));
    }
  
    private void handle54BinOp(List<Operation> operations, State state, int line, Expression.BinaryOperation op) {
      operations.Add(new RegisterSet(line, code.A(line), Expression.make(op, state.r.getExpression(code.B(line), line), state.r.getExpression(code.C(line), line))));
    }
  
    private void handle54BinKOp(List<Operation> operations, State state, int line, Expression.BinaryOperation op) {
      if(line + 1 > code.Length || code.op(line + 1) != Op.MMBINK) throw new InvalidOperationException();
      Expression left = state.r.getExpression(code.B(line), line);
      Expression right = f.getConstantExpression(code.C(line));
      if(code.k(line + 1)) {
        Expression temp = left;
        left = right;
        right = temp;
      }
      operations.Add(new RegisterSet(line, code.A(line), Expression.make(op, left, right)));
    }
  
    private void handleUnaryOp(List<Operation> operations, State state, int line, Expression.UnaryOperation op) {
      operations.Add(new RegisterSet(line, code.A(line), Expression.make(op, state.r.getExpression(code.B(line), line))));
    }
  
    private void handleSetList(List<Operation> operations, State state, int line, int stack, int count, int offset) {
      Expression table = state.r.getValue(stack, line);
      for(int i = 1; i <= count; i++) { UnluacAbort.Check();
        operations.Add(new TableSet(line, table, ConstantExpression.createInteger(offset + i), state.r.getExpression(stack + i, line), false, state.r.getUpdated(stack + i, line)));
      }
    }
  
    private List<Operation> processLine(State state, int line) {
      Registers r = state.r;
      byte[] flags = state.flags;
      List<Operation> operations = new List<Operation>();
      int A = code.A(line);
      int B = code.B(line);
      int C = code.C(line);
      int Bx = code.Bx(line);
      switch(code.op(line).id) {
        case OpId.MOVE:
          operations.Add(new RegisterSet(line, A, r.getExpression(B, line)));
          break;
        case OpId.LOADI:
          operations.Add(new RegisterSet(line, A, ConstantExpression.createInteger(code.sBx(line))));
          break;
        case OpId.LOADF:
          operations.Add(new RegisterSet(line, A, ConstantExpression.createDouble((double) code.sBx(line))));
          break;
        case OpId.LOADK:
          operations.Add(new RegisterSet(line, A, f.getConstantExpression(Bx)));
          break;
        case OpId.LOADKX:
          if(line + 1 > code.Length || code.op(line + 1) != Op.EXTRAARG) throw new InvalidOperationException();
          operations.Add(new RegisterSet(line, A, f.getConstantExpression(code.Ax(line + 1))));
          break;
        case OpId.LOADBOOL:
          operations.Add(new RegisterSet(line, A, ConstantExpression.createBoolean(B != 0)));
          break;
        case OpId.LOADFALSE:
        case OpId.LFALSESKIP:
          operations.Add(new RegisterSet(line, A, ConstantExpression.createBoolean(false)));
          break;
        case OpId.LOADTRUE:
          operations.Add(new RegisterSet(line, A, ConstantExpression.createBoolean(true)));
          break;
        case OpId.LOADNIL:
          operations.Add(new LoadNil(line, A, B));
          break;
        case OpId.LOADNIL52:
          operations.Add(new LoadNil(line, A, A + B));
          break;
        case OpId.GETGLOBAL:
          operations.Add(new RegisterSet(line, A, f.getGlobalExpression(Bx)));
          break;
        case OpId.SETGLOBAL:
          operations.Add(new GlobalSet(line, f.getGlobalName(Bx), r.getExpression(A, line)));
          break;
        case OpId.GETUPVAL:
          operations.Add(new RegisterSet(line, A, upvalues.getExpression(B)));
          break;
        case OpId.SETUPVAL:
          operations.Add(new UpvalueSet(line, upvalues.getName(B), r.getExpression(A, line)));
          break;
        case OpId.GETTABUP:
          operations.Add(new RegisterSet(line, A, new TableReference(upvalues.getExpression(B), r.getKExpression(C, line))));
          break;
        case OpId.GETTABUP54:
          operations.Add(new RegisterSet(line, A, new TableReference(upvalues.getExpression(B), f.getConstantExpression(C))));
          break;
        case OpId.GETTABLE:
          operations.Add(new RegisterSet(line, A, new TableReference(r.getExpression(B, line), r.getKExpression(C, line))));
          break;
        case OpId.GETTABLE54:
          operations.Add(new RegisterSet(line, A, new TableReference(r.getExpression(B, line), r.getExpression(C, line))));
          break;
        case OpId.GETI:
          operations.Add(new RegisterSet(line, A, new TableReference(r.getExpression(B, line), ConstantExpression.createInteger(C))));
          break;
        case OpId.GETFIELD:
          operations.Add(new RegisterSet(line, A, new TableReference(r.getExpression(B, line), f.getConstantExpression(C))));
          break;
        case OpId.SETTABLE:
          operations.Add(new TableSet(line, r.getExpression(A, line), r.getKExpression(B, line), r.getKExpression(C, line), true, line));
          break;
        case OpId.SETTABLE54:
          operations.Add(new TableSet(line, r.getExpression(A, line), r.getExpression(B, line), r.getKExpression54(C, code.k(line), line), true, line));
          break;
        case OpId.SETI:
          operations.Add(new TableSet(line, r.getExpression(A, line), ConstantExpression.createInteger(B), r.getKExpression54(C, code.k(line), line), true, line));
          break;
        case OpId.SETFIELD:
          operations.Add(new TableSet(line, r.getExpression(A, line), f.getConstantExpression(B), r.getKExpression54(C, code.k(line), line), true, line));
          break;
        case OpId.SETTABUP:
          operations.Add(new TableSet(line, upvalues.getExpression(A), r.getKExpression(B, line), r.getKExpression(C, line), true, line));
          break;
        case OpId.SETTABUP54:
          operations.Add(new TableSet(line, upvalues.getExpression(A), f.getConstantExpression(B), r.getKExpression54(C, code.k(line), line), true, line));
          break;
        case OpId.NEWTABLE50:
          operations.Add(new RegisterSet(line, A, new TableLiteral(fb2int50(B), C == 0 ? 0 : 1 << C)));
          break;
        case OpId.NEWTABLE:
          operations.Add(new RegisterSet(line, A, new TableLiteral(fb2int(B), fb2int(C))));
          break;
        case OpId.NEWTABLE54: {
          if(code.op(line + 1) != Op.EXTRAARG) throw new InvalidOperationException();
          int arraySize = C;
          if(code.k(line)) {
            arraySize += code.Ax(line + 1) * (code.getExtractor().C.max() + 1);
          }
          operations.Add(new RegisterSet(line, A, new TableLiteral(arraySize, B == 0 ? 0 : (1 << (B - 1)))));
          break;
        }
        case OpId.SELF: {
          // We can later determine if : syntax was used by comparing subexpressions with ==
          Expression common = r.getExpression(B, line);
          operations.Add(new RegisterSet(line, A + 1, common));
          operations.Add(new RegisterSet(line, A, new TableReference(common, r.getKExpression(C, line))));
          break;
        }
        case OpId.SELF54: {
          // We can later determine if : syntax was used by comparing subexpressions with ==
          Expression common = r.getExpression(B, line);
          operations.Add(new RegisterSet(line, A + 1, common));
          operations.Add(new RegisterSet(line, A, new TableReference(common, r.getKExpression54(C, code.k(line), line))));
          break;
        }
        case OpId.ADD:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.ADD);
          break;
        case OpId.SUB:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.SUB);
          break;
        case OpId.MUL:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.MUL);
          break;
        case OpId.DIV:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.DIV);
          break;
        case OpId.IDIV:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.IDIV);
          break;
        case OpId.MOD:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.MOD);
          break;
        case OpId.POW:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.POW);
          break;
        case OpId.BAND:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.BAND);
          break;
        case OpId.BOR:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.BOR);
          break;
        case OpId.BXOR:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.BXOR);
          break;
        case OpId.SHL:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.SHL);
          break;
        case OpId.SHR:
          handle50BinOp(operations, state, line, Expression.BinaryOperation.SHR);
          break;
        case OpId.ADD54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.ADD);
          break;
        case OpId.SUB54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.SUB);
          break;
        case OpId.MUL54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.MUL);
          break;
        case OpId.DIV54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.DIV);
          break;
        case OpId.IDIV54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.IDIV);
          break;
        case OpId.MOD54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.MOD);
          break;
        case OpId.POW54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.POW);
          break;
        case OpId.BAND54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.BAND);
          break;
        case OpId.BOR54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.BOR);
          break;
        case OpId.BXOR54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.BXOR);
          break;
        case OpId.SHL54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.SHL);
          break;
        case OpId.SHR54:
          handle54BinOp(operations, state, line, Expression.BinaryOperation.SHR);
          break;
        case OpId.ADDI: {
          if(line + 1 > code.Length || code.op(line + 1) != Op.MMBINI) throw new InvalidOperationException();
          Expression.BinaryOperation op = decodeBinOp(code.C(line + 1));
          int immediate = code.sC(line);
          bool swap = false;
          if(code.k(line + 1)) {
            if(op != Expression.BinaryOperation.ADD) {
              throw new InvalidOperationException();
            }
            swap = true;
          } else {
            if(op == Expression.BinaryOperation.ADD) {
              // do nothing
            } else if(op == Expression.BinaryOperation.SUB) {
              immediate = -immediate;
            } else {
              throw new InvalidOperationException();
            }
          }
          Expression left = r.getExpression(B, line);
          Expression right = ConstantExpression.createInteger(immediate);
          if(swap) {
            Expression temp = left;
            left = right;
            right = temp;
          }
          operations.Add(new RegisterSet(line, A, Expression.make(op, left, right)));
          break;
        }
        case OpId.ADDK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.ADD);
          break;
        case OpId.SUBK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.SUB);
          break;
        case OpId.MULK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.MUL);
          break;
        case OpId.DIVK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.DIV);
          break;
        case OpId.IDIVK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.IDIV);
          break;
        case OpId.MODK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.MOD);
          break;
        case OpId.POWK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.POW);
          break;
        case OpId.BANDK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.BAND);
          break;
        case OpId.BORK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.BOR);
          break;
        case OpId.BXORK:
          handle54BinKOp(operations, state, line, Expression.BinaryOperation.BXOR);
          break;
        case OpId.SHRI: {
          if(line + 1 > code.Length || code.op(line + 1) != Op.MMBINI) throw new InvalidOperationException();
          int immediate = code.sC(line);
          Expression.BinaryOperation op = decodeBinOp(code.C(line + 1));
          if(op == Expression.BinaryOperation.SHR) {
            // okay
          } else if(op == Expression.BinaryOperation.SHL) {
            immediate = -immediate;
          } else {
            throw new InvalidOperationException();
          }
          operations.Add(new RegisterSet(line, A, Expression.make(op, r.getExpression(B, line), ConstantExpression.createInteger(immediate))));
          break;
        }
        case OpId.SHLI: {
          operations.Add(new RegisterSet(line, A, Expression.make(Expression.BinaryOperation.SHL, ConstantExpression.createInteger(code.sC(line)), r.getExpression(B, line))));
          break;
        }
        case OpId.MMBIN:
        case OpId.MMBINI:
        case OpId.MMBINK:
          /* Do nothing ... handled with preceding operation. */
          break;
        case OpId.UNM:
          handleUnaryOp(operations, state, line, Expression.UnaryOperation.UNM);
          break;
        case OpId.NOT:
          handleUnaryOp(operations, state, line, Expression.UnaryOperation.NOT);
          break;
        case OpId.LEN:
          handleUnaryOp(operations, state, line, Expression.UnaryOperation.LEN);
          break;
        case OpId.BNOT:
          handleUnaryOp(operations, state, line, Expression.UnaryOperation.BNOT);
          break;
        case OpId.CONCAT: {
          Expression value = r.getExpression(C, line);
          //Remember that CONCAT is right associative.
          while(C-- > B) { UnluacAbort.Check();
            value = Expression.make(Expression.BinaryOperation.CONCAT, r.getExpression(C, line), value);
          }
          operations.Add(new RegisterSet(line, A, value));        
          break;
        }
        case OpId.CONCAT54: {
          if(B < 2) throw new InvalidOperationException();
          B--;
          Expression value = r.getExpression(A + B, line);
          while(B-- > 0) { UnluacAbort.Check();
            value = Expression.make(Expression.BinaryOperation.CONCAT, r.getExpression(A + B, line), value);
          }
          operations.Add(new RegisterSet(line, A, value));        
          break;
        }
        case OpId.JMP: case OpId.JMP52: case OpId.JMP54:
        case OpId.EQ: case OpId.LT: case OpId.LE:
        case OpId.EQ54: case OpId.LT54: case OpId.LE54:
        case OpId.EQK: case OpId.EQI: case OpId.LTI: case OpId.LEI: case OpId.GTI: case OpId.GEI:
        case OpId.TEST: case OpId.TEST54:
          /* Do nothing ... handled with branches */
          break;
        case OpId.TEST50: {
          if(getNoDebug() && A != B) {
            operations.Add(new RegisterSet(line, A, Expression.make(Expression.BinaryOperation.OR, r.getExpression(B, line), initialExpression(state, A, line))));
          }
          break;
        }
        case OpId.TESTSET: case OpId.TESTSET54: {
          if(getNoDebug()) {
            operations.Add(new RegisterSet(line, A, Expression.make(Expression.BinaryOperation.OR, r.getExpression(B, line), initialExpression(state, A, line))));
          }
          break;
        }
        case OpId.CALL: {
          bool multiple = (C >= 3 || C == 0);
          if(B == 0) B = registers - A;
          if(C == 0) C = registers - A + 1;
          Expression function = r.getExpression(A, line);
          Expression[] arguments = new Expression[B - 1];
          for(int register = A + 1; register <= A + B - 1; register++) { UnluacAbort.Check();
            arguments[register - A - 1] = r.getExpression(register, line);
          }
          FunctionCall value = new FunctionCall(function, arguments, multiple);
          if(C == 1 && !(A > 0 && (!r.isLocal(A - 1, line) || r.isNewLocal(A - 1, line)))) {
            operations.Add(new CallOperation(line, value));
          } else {
            if(C == 1) C = 2;
            if(C == 2 && !multiple) {
              operations.Add(new RegisterSet(line, A, value));
            } else {
              operations.Add(new MultipleRegisterSet(line, A, A + C - 2, value));
            }
          }
          break;
        }
        case OpId.TAILCALL:
        case OpId.TAILCALL54: {
          if(B == 0) B = registers - A;
          Expression function = r.getExpression(A, line);
          Expression[] arguments = new Expression[B - 1];
          for(int register = A + 1; register <= A + B - 1; register++) { UnluacAbort.Check();
            arguments[register - A - 1] = r.getExpression(register, line);
          }
          FunctionCall value = new FunctionCall(function, arguments, true);
          operations.Add(new ReturnOperation(line, value));
          flags[line + 1] |= (byte) Flag.SKIP.bit;
          break;
        }
        case OpId.RETURN:
        case OpId.RETURN54: {
          if(B == 0) B = registers - A + 1;
          Expression[] values = new Expression[B - 1];
          for(int register = A; register <= A + B - 2; register++) { UnluacAbort.Check();
            values[register - A] = r.getExpression(register, line);
          }
          operations.Add(new ReturnOperation(line, values));
          break;
        }
        case OpId.RETURN0:
          operations.Add(new ReturnOperation(line, new Expression[0]));
          break;
        case OpId.RETURN1:
          operations.Add(new ReturnOperation(line, new Expression[] {r.getExpression(A, line)}));
          break;
        case OpId.FORLOOP: case OpId.FORLOOP54:
        case OpId.FORPREP: case OpId.FORPREP54:
        case OpId.TFORPREP: case OpId.TFORPREP54:
        case OpId.TFORCALL: case OpId.TFORCALL54:
        case OpId.TFORLOOP: case OpId.TFORLOOP52: case OpId.TFORLOOP54:
          /* Do nothing ... handled with branches */
          break;
        case OpId.SETLIST50: {
          handleSetList(operations, state, line, A, 1 + Bx % 32, Bx - Bx % 32);
          break;
        }
        case OpId.SETLISTO: {
          handleSetList(operations, state, line, A, registers - A - 1, Bx - Bx % 32);
          break;
        }
        case OpId.SETLIST: {
          if(C == 0) {
            C = code.codepoint(line + 1);
            flags[line + 1] |= (byte) Flag.SKIP.bit;
          }
          if(B == 0) {
            B = registers - A - 1;
          }
          handleSetList(operations, state, line, A, B, (C - 1) * 50);
          break;
        }
        case OpId.SETLIST52: {
          if(C == 0) {
            if(line + 1 > code.Length || code.op(line + 1) != Op.EXTRAARG) throw new InvalidOperationException();
            C = code.Ax(line + 1);
            flags[line + 1] |= (byte) Flag.SKIP.bit;
          }
          if(B == 0) {
            B = registers - A - 1;
          }
          handleSetList(operations, state, line, A, B, (C - 1) * 50);
          break;
        }
        case OpId.SETLIST54: {
          if(code.k(line)) {
            if(line + 1 > code.Length || code.op(line + 1) != Op.EXTRAARG) throw new InvalidOperationException();
            C += code.Ax(line + 1) * (code.getExtractor().C.max() + 1);
            flags[line + 1] |= (byte) Flag.SKIP.bit;
          }
          if(B == 0) {
            B = registers - A - 1;
          }
          handleSetList(operations, state, line, A, B, C);
          break;
        }
        case OpId.TBC:
          r.getDeclaration(A, line).tbc = true;
          break;
        case OpId.CLOSE:
          break;
        case OpId.CLOSURE: {
          LFunction f = functions[Bx];
          operations.Add(new RegisterSet(line, A, new ClosureExpression(f, line + 1)));
          if(function.header.version.upvaluedeclarationtype.get() == Version.UpvalueDeclarationType.INLINE) {
            // Handle upvalue declarations
            for(int i = 0; i < f.numUpvalues; i++) { UnluacAbort.Check();
              LUpvalue upvalue = f.upvalues[i];
              switch(code.op(line + 1 + i).id) {
                case OpId.MOVE:
                  upvalue.instack = true;
                  break;
                case OpId.GETUPVAL:
                  upvalue.instack = false;
                  break;
                default:
                  throw new InvalidOperationException();
              }
              upvalue.idx = code.B(line + 1 + i);
              flags[line + 1 + i] |= (byte) Flag.SKIP.bit;
            }
          }
          break;
        }
        case OpId.VARARGPREP:
          /* Do nothing ... internal operation */
          break;
        case OpId.VARARG: {
          bool multiple = (B != 2);
        
          // B == 1 means no registers are set; this should only happen when the VARARG
          // appears on the right-hand side of an assignment without enough targets.
          // Should be multiple (as not adjusted "(...)"), and we need to pretend it's
          // an actual operation so we can capture it...
          // (luac allocates stack space even though it doesn't technically use it)
          if(B == 1) B = 2;
        
          if(B == 0) B = registers - A + 1;
          Expression value = new Vararg(B - 1, multiple);
          operations.Add(new MultipleRegisterSet(line, A, A + B - 2, value));
          break;
        }
        case OpId.VARARG54: {
          bool multiple = (C != 2);
          if(C == 1) C = 2; // see above
          if(C == 0) C = registers - A + 1;
          Expression value = new Vararg(C - 1, multiple);
          operations.Add(new MultipleRegisterSet(line, A, A + C - 2, value));
          break;
        }
        case OpId.EXTRAARG:
        case OpId.EXTRABYTE:
          /* Do nothing ... handled by previous instruction */
          break;
        case OpId.DEFAULT:
        case OpId.DEFAULT54:
          throw new InvalidOperationException();
      }
      return operations;
    }
  
    private Expression initialExpression(State state, int register, int line) {
      if(line == 1) {
        if(register < function.numParams) throw new InvalidOperationException();
        return ConstantExpression.createNil(line);
      } else {
        return state.r.getExpression(register, line - 1);
      }
    }
  
    private Assignment processOperation(State state, Operation operation, int line, int nextLine, Block block) {
      Registers r = state.r;
      byte[] flags = state.flags;
      Assignment assign = null;
      List<Statement> stmts = operation.process(r, block);
      if(stmts.Count == 1) {
        Statement stmt = stmts[0];
        if(stmt is Assignment) {
          assign = (Assignment) stmt;
        }
        //Console.WriteLine("-- added statemtent @" + line);
        if(assign != null) {
          bool declare = false;
          foreach(Declaration newLocal in r.getNewLocals(line, block.closeRegister)) { UnluacAbort.Check();
            if(assign.getFirstTarget().isDeclaration(newLocal)) {
              declare = true;
              break;
            }
          }
          //Console.WriteLine("-- checking for multiassign @" + nextLine);
          while(!declare && nextLine < block.end) { UnluacAbort.Check();
            Op op = code.op(nextLine);
            if(isMoveIntoTarget(r, nextLine)) {
              //Console.WriteLine("-- found multiassign @" + nextLine);
              Target target = getMoveIntoTargetTarget(r, nextLine, line + 1);
              Expression value = getMoveIntoTargetValue(r, nextLine, line + 1); //updated?
              assign.addFirst(target, value, nextLine);
              flags[nextLine] |= (byte) Flag.SKIP.bit;
              nextLine++;
            } else if(op == Op.MMBIN || op == Op.MMBINI || op == Op.MMBINK || code.isUpvalueDeclaration(nextLine)) {
              // skip
              nextLine++;
            } else {
              break;
            }
          }
          if(line >= 2 && isMoveIntoTarget(r, line)) {
            int lastUsed = getMoveIntoTargetValueRegister(r, line, line);
            int lastLoaded = getRegister(line - 1);
            if(!r.isLocal(lastLoaded, line - 1)) {
              while(lastUsed < lastLoaded) { UnluacAbort.Check();
                lastUsed++;
                assign.addExcessValue(r.getValue(lastUsed, line), r.getUpdated(lastUsed, line), lastUsed);
              }
            }
          }
        }
      }
      foreach(Statement stmt in stmts) { UnluacAbort.Check();
        block.addStatement(stmt);
      }
      return assign;
    }
  
    public virtual bool hasStatement(int begin, int end) {
      if(begin <= end) {
        State state = new State();
        state.r = new Registers(registers, length, declList, f, getNoDebug());
        state.outer = new OuterBlock(function, code.Length);
        Block scoped = new DoEndBlock(function, begin, end + 1);
        state.flags = new byte[code.Length + 1];
        List<Block> blocks = new List<Block> { state.outer, scoped };
        processSequence(state, blocks, 1, code.Length);
        return !scoped.isEmpty();
      } else {
        return false;
      }
    }
  
    private void processSequence(State state, List<Block> blocks, int begin, int end) {
      Registers r = state.r;
      int blockContainerIndex = 0;
      int blockStatementIndex = 0;
      List<Block> blockContainers = new List<Block>(blocks.Count);
      List<Block> blockStatements = new List<Block>(blocks.Count);
      foreach(Block block in blocks) { UnluacAbort.Check();
        if(block.isContainer()) {
          blockContainers.Add(block);
        } else {
          blockStatements.Add(block);
        }
      }
      Stack<Block> blockStack = new Stack<Block>();
      blockStack.push(blockContainers[blockContainerIndex++]);
    
      byte[] flags = state.flags;
      bool[] labels_handled = new bool[code.Length + 1];
    
      int line = 1;
      while(true) { UnluacAbort.Check();
        int nextline = line;
        List<Operation> operations = null;
        List<Declaration> prevLocals = null;
        List<Declaration> newLocals = null;
      
        // Handle container blocks
        if(blockStack.peek().end <= line) {
          Block endingBlock = blockStack.pop();
          Operation operation = endingBlock.process(this);
          if(blockStack.isEmpty()) return;
          if(operation == null) throw new InvalidOperationException();
          operations = new List<Operation> { operation };
          prevLocals = r.getNewLocals(line - 1);
        } else {
          List<Declaration> locals0 = r.getNewLocals(line, blockStack.peek().closeRegister);
          while(blockContainerIndex < blockContainers.Count && blockContainers[blockContainerIndex].begin <= line) { UnluacAbort.Check();
            Block next = blockContainers[blockContainerIndex++];
            if(!locals0.isEmpty() && next.allowsPreDeclare() &&
              (locals0[0].end > next.scopeEnd() || locals0[0].register < next.closeRegister)
            ) {
              Assignment declaration = new Assignment();
              int declareEnd = locals0[0].end;
              declaration.declare(locals0[0].begin);
              while(!locals0.isEmpty() && locals0[0].end == declareEnd && (next.closeRegister == -1 || locals0[0].register < next.closeRegister)) { UnluacAbort.Check();
                Declaration decl = locals0[0];
                declaration.addLast(new VariableTarget(decl), ConstantExpression.createNil(line), line);
                locals0.RemoveAt(0);
              }
              blockStack.peek().addStatement(declaration);
            }
          
            if(!next.hasHeader()) {
              if(!labels_handled[line] && ((flags[line] & Flag.LABELS.bit) != 0)) {
                blockStack.peek().addStatement(new Label(line));
                labels_handled[line] = true;
              }
            }
          
            blockStack.push(next);
            if(scopedInitDecls.TryGetValue(next, out var scopedDecls)) {
              Assignment declaration = new Assignment();
              declaration.declare(0);
              foreach(Declaration decl in scopedDecls) { UnluacAbort.Check();
                declaration.addLast(new VariableTarget(decl), ConstantExpression.createNil(line), line);
              }
              next.addStatement(declaration);
            }
          }
        
          if(!labels_handled[line] && ((flags[line] & Flag.LABELS.bit) != 0)) {
            blockStack.peek().addStatement(new Label(line));
            labels_handled[line] = true;
          }
        
        }
      
        Block block = blockStack.peek();
      
        r.startLine(line);
      
        // Handle other sources of operations (after pushing any new container block)
        if(operations == null) {
          if(blockStatementIndex < blockStatements.Count && blockStatements[blockStatementIndex].begin <= line) {
            Block blockStatement = blockStatements[blockStatementIndex++];
            Operation operation = blockStatement.process(this);
            operations = new List<Operation> { operation };
          } else {
            // After all blocks are handled for a line, we will reach here
            nextline = line + 1;
            if(!((flags[line] & Flag.SKIP.bit) != 0) && line >= begin && line <= end) {
              operations = processLine(state, line);
            } else {
              operations = new List<Operation>();
            }
            if(line >= begin && line <= end) {
              newLocals = r.getNewLocals(line, block.closeRegister);
            }
          }
        }
      
        // Need to capture the assignment (if any) to attach local variable declarations
        Assignment assignment = null;
      
        foreach(Operation operation in operations) { UnluacAbort.Check();
          Assignment operationAssignment = processOperation(state, operation, line, nextline, block);
          if(operationAssignment != null) {
            assignment = operationAssignment;
          }
        }
      
        // Some declarations may be swallowed by assignment blocks.
        // These are restored via prevLocals
        List<Declaration> locals = newLocals;
        if(assignment != null && prevLocals != null) {
          locals = prevLocals;
        }
        if(locals != null && !locals.isEmpty()) {
          int scopeEnd = -1;
          if(assignment == null) {
            // Create a new Assignment to hold the declarations
            assignment = new Assignment();
            block.addStatement(assignment);
          } else {
            foreach(Declaration decl in locals) { UnluacAbort.Check();
              if(assignment.assigns(decl)) {
                scopeEnd = decl.end;
                break;
              }
            }
          }
        
          bool firstProcess = !assignment.isDeclaration();
          assignment.declare(locals[0].begin);
          int lastAssigned = locals[0].register;
          foreach(Declaration decl in locals) { UnluacAbort.Check();
            if((scopeEnd == -1 || decl.end == scopeEnd) && decl.register >= block.closeRegister) {
              assignment.addLast(new VariableTarget(decl), r.getValue(decl.register, line + 1), r.getUpdated(decl.register, line - 1));
              lastAssigned = decl.register;
            }
          }
        
          if(firstProcess) {
            // only populate once (excess detection can fail on later lines)
            int lastLoaded = getRegister(line);
            while(lastAssigned < lastLoaded) { UnluacAbort.Check();
              lastAssigned++;
              assignment.addExcessValue(r.getValue(lastAssigned, line + 1), r.getUpdated(lastAssigned, line), lastAssigned);
            }
          }
        }
      
        line = nextline;
      }
    }
  
    private bool isMoveIntoTarget(Registers r, int line) {
      if(code.isUpvalueDeclaration(line)) return false;
      switch(code.op(line).id) {
        case OpId.MOVE:
          return r.isAssignable(code.A(line), line) && !r.isLocal(code.B(line), line);
        case OpId.SETUPVAL:
        case OpId.SETGLOBAL:
          return !r.isLocal(code.A(line), line);
        case OpId.SETTABLE:
        case OpId.SETTABUP: {
          int C = code.C(line);
          if(f.isConstant(C)) {
            return false;
          } else {
            return !r.isLocal(C, line);
          }
        }
        case OpId.SETTABLE54:
        case OpId.SETI:
        case OpId.SETFIELD:
        case OpId.SETTABUP54: {
          if(code.k(line)) {
            return false;
          } else {
            return !r.isLocal(code.C(line), line);
          }
        }
        default:
          return false;
      }
    }
  
    private Target getMoveIntoTargetTarget(Registers r, int line, int previous) {
      switch(code.op(line).id) {
        case OpId.MOVE:
          return r.getTarget(code.A(line), line);
        case OpId.SETUPVAL:
          return new UpvalueTarget(upvalues.getName(code.B(line)));
        case OpId.SETGLOBAL:
          return new GlobalTarget(f.getGlobalName(code.Bx(line)));
        case OpId.SETTABLE:
          return new TableTarget(r.getExpression(code.A(line), previous), r.getKExpression(code.B(line), previous));
        case OpId.SETTABLE54:
          return new TableTarget(r.getExpression(code.A(line), previous), r.getExpression(code.B(line), previous));
        case OpId.SETI:
          return new TableTarget(r.getExpression(code.A(line), previous), ConstantExpression.createInteger(code.B(line)));
        case OpId.SETFIELD:
          return new TableTarget(r.getExpression(code.A(line), previous), f.getConstantExpression(code.B(line)));
        case OpId.SETTABUP: {
          int A = code.A(line);
          int B = code.B(line);
          return new TableTarget(upvalues.getExpression(A), r.getKExpression(B, previous));
        }
        case OpId.SETTABUP54: {
          int A = code.A(line);
          int B = code.B(line);
          return new TableTarget(upvalues.getExpression(A), f.getConstantExpression(B));
        }
        default:
          throw new InvalidOperationException();
      }
    }
  
    private Expression getMoveIntoTargetValue(Registers r, int line, int previous) {
      int A = code.A(line);
      int B = code.B(line);
      int C = code.C(line);
      switch(code.op(line).id) {
        case OpId.MOVE:
          return r.getValue(B, previous);
        case OpId.SETUPVAL:
        case OpId.SETGLOBAL:
          return r.getExpression(A, previous);
        case OpId.SETTABLE:
        case OpId.SETTABUP:
          if(f.isConstant(C)) {
            throw new InvalidOperationException();
          } else {
            return r.getExpression(C, previous);
          }
        case OpId.SETTABLE54:
        case OpId.SETI:
        case OpId.SETFIELD:
        case OpId.SETTABUP54:
          if(code.k(line)) {
            throw new InvalidOperationException();
          } else {
            return r.getExpression(C, previous);
          }
        default:
          throw new InvalidOperationException();
      }
    }
  
    private int getMoveIntoTargetValueRegister(Registers r, int line, int previous) {
      int A = code.A(line);
      int B = code.B(line);
      int C = code.C(line);
      switch(code.op(line).id) {
        case OpId.MOVE:
          return B;
        case OpId.SETUPVAL:
        case OpId.SETGLOBAL:
          return A;
        case OpId.SETTABLE:
        case OpId.SETTABUP:
          if(f.isConstant(C)) {
            throw new InvalidOperationException();
          } else {
            return C;
          }
        case OpId.SETTABLE54:
        case OpId.SETI:
        case OpId.SETFIELD:
        case OpId.SETTABUP54:
          if(code.k(line)) {
            throw new InvalidOperationException();
          } else {
            return C;
          }
        default:
          throw new InvalidOperationException();
      }
    }
  
    public virtual int getRegister(int line) {
      while(code.isUpvalueDeclaration(line) || code.op(line) == Op.EXTRAARG || code.op(line) == Op.EXTRABYTE) { UnluacAbort.Check();
        if(line == 1) return -1;
        line--;
      }
      return code.register(line);
    }
  
  }
}
