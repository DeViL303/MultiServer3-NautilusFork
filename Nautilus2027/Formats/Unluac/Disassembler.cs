// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).

namespace Nautilus2027.Unluac
{
  public class Disassembler {

    private LFunction function;
    private Code code;
    private string name;
    private string parent;
  
    public Disassembler(LFunction function) : this(function, "main", null) {
    }
  
    private Disassembler(LFunction function, string name, string parent) {
      this.function = function;
      this.code = new Code(function);
      this.name = name;
      this.parent = parent;
    }
  
    public void disassemble(Output @out) {
      disassemble(@out, 0, 0);
    }
  
    private void disassemble(Output @out, int level, int index) {
      int print_flags = PrintFlag.DISASSEMBLER;
      if(parent == null) {
        @out.println(".version\t" + function.header.version.getName());
        @out.println();
      
        foreach(Directive directive in function.header.lheader_type.get_directives()) { UnluacAbort.Check();
          directive.disassemble(@out, function.header, function.header.lheader);
        }
        @out.println();
      
        if(function.header.typemap != function.header.version.getTypeMap()) {
          TypeMap typemap = function.header.typemap;
          for(int typecode = 0; typecode < typemap.size(); typecode++) { UnluacAbort.Check();
            Type type = typemap.get(typecode);
            if(type != null) {
              @out.println(Directive.TYPE.token + "\t" + typecode + "\t" + type.name);
            }
          }
          @out.println();
        }
      
        if(function.header.opmap != function.header.version.getOpcodeMap()) {
          OpcodeMap opmap = function.header.opmap;
          for(int opcode = 0; opcode < opmap.size(); opcode++) { UnluacAbort.Check();
            Op op = opmap.get(opcode);
            if(op != null) {
              @out.println(Directive.OP.token + "\t" + opcode + "\t" + op.name);
            }
          }
          @out.println();
        }
      }
    
      string fullname;
      if(parent == null) {
        fullname = name;
      } else {
        fullname = parent + "/" + name;
      }
      @out.println(".function\t" + fullname);
      @out.println();
    
      foreach(Directive directive in function.header.function.get_directives()) { UnluacAbort.Check();
        directive.disassemble(@out, function.header, function, print_flags);
      }
      @out.println();
    
      if(function.locals.Length > 0) {
        for(int local = 1; local <= function.locals.Length; local++) { UnluacAbort.Check();
          LLocal l = function.locals[local - 1];
          @out.println(".local\t" + l.name.toPrintString(print_flags) + "\t" + l.start + "\t" + l.end);
        }
        @out.println();
      }
    
      if(function.upvalues.Length > 0) {
        for(int upvalue = 1; upvalue <= function.upvalues.Length; upvalue++) { UnluacAbort.Check();
          LUpvalue u = function.upvalues[upvalue - 1];
          @out.println(".upvalue\t" + StringUtils.toPrintString(u.name) + "\t" + u.idx + "\t" + (u.instack ? "true" : "false"));
        }
        @out.println();
      }
    
      if(function.constants.Length > 0) {
        for(int constant = 1; constant <= function.constants.Length; constant++) { UnluacAbort.Check();
          @out.println(".constant\tk" + (constant - 1) + "\t" + function.constants[constant - 1].toPrintString(print_flags));
        }
        @out.println();
      }
    
      bool[] label = new bool[function.code.Length];
      for(int line = 1; line <= function.code.Length; line++) { UnluacAbort.Check();
        Op op = code.op(line);
        if(op != null && op.hasJump()) {
          int target = code.target(line);
          if(target >= 1 && target <= label.Length) {
            label[target - 1] = true;
          }
        }
      }
    
      int abslineinfoindex = 0;
      int upvalue_count = 0;
    
      for(int line = 1; line <= function.code.Length; line++) { UnluacAbort.Check();
        if(label[line - 1]) {
          @out.println(".label\t" + "l" + line);
        }
        if(function.abslineinfo != null && abslineinfoindex < function.abslineinfo.Length && function.abslineinfo[abslineinfoindex].pc == line - 1) {
          LAbsLineInfo info = function.abslineinfo[abslineinfoindex++];
          @out.println(".abslineinfo\t" + info.pc + "\t" + info.line);
        }
        if(line <= function.lines.Length) {
          @out.print(".line\t" + function.lines[line - 1] + "\t");
        }
        Op op = code.op(line);
        string cpLabel = null;
        if(op != null && op.hasJump()) {
          int target = code.target(line);
          if(target >= 1 && target <= code.Length) {
            cpLabel = "l" + target;
          }
        }
        if(op == null) {
          @out.println(Op.defaultToString(print_flags, function, code.codepoint(line), function.header.version, code.getExtractor(), upvalue_count > 0));
        } else {
          @out.println(op.codePointToString(print_flags, function, code.codepoint(line), code.getExtractor(), cpLabel, upvalue_count > 0));
        }
        if(upvalue_count > 0) {
          upvalue_count--;
        } else {
          if(op == Op.CLOSURE && function.header.version.upvaluedeclarationtype.get() == Version.UpvalueDeclarationType.INLINE) {
            int f = code.Bx(line);
            if(f >= 0 && f < function.functions.Length) {
              LFunction closed = function.functions[f];
              if(closed.numUpvalues > 0) {
                upvalue_count = closed.numUpvalues;
              }
            }
          }
        }
        //@out.println("\t" + code.opcode(line) + " " + code.A(line) + " " + code.B(line) + " " + code.C(line) + " " + code.Bx(line) + " " + code.sBx(line) + " " + code.codepoint(line));
      }
      for(int line = function.code.Length + 1; line <= function.lines.Length; line++) { UnluacAbort.Check();
        if(function.abslineinfo != null && abslineinfoindex < function.abslineinfo.Length && function.abslineinfo[abslineinfoindex].pc == line - 1) {
          LAbsLineInfo info = function.abslineinfo[abslineinfoindex++];
          @out.println(".abslineinfo\t" + info.pc + "\t" + info.line);
        }
        @out.println(".line\t" + function.lines[line - 1]);
      }
      if(function.abslineinfo != null) {
        while(abslineinfoindex < function.abslineinfo.Length) { UnluacAbort.Check();
          LAbsLineInfo info = function.abslineinfo[abslineinfoindex++];
          @out.println(".abslineinfo\t" + info.pc + "\t" + info.line);
        }
      }
      @out.println();
    
      int subindex = 0;
      foreach(LFunction child in function.functions) { UnluacAbort.Check();
        new Disassembler(child, "f" + subindex, fullname).disassemble(@out, level + 1, subindex);
        subindex++;
      }
    }
  
  }
}
