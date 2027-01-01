// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class VariableFinder {

    internal class RegisterState {
    
      public RegisterState() {
        last_written = 1;
        last_read = -1;
        read_count = 0;
        temporary = false;
        local = false;
        read = false;
        written = false;
      }
    
      public int last_written;
      public int last_read;
      public int read_count;
      public bool temporary;
      public bool local;
      public bool read;
      public bool written;
    }
  
    internal class RegisterStates {
    
      public RegisterStates(int registers, int lines) {
        this.registers = registers;
        this.lines = lines;
        states = new RegisterState[lines][];
        for(int i = 0; i < lines; i++) states[i] = new RegisterState[registers];
        for(int line = 0; line < lines; line++) { UnluacAbort.Check();
          for(int register = 0; register < registers; register++) { UnluacAbort.Check();
            states[line][register] = new RegisterState();
          }
        }
      }
    
      public virtual RegisterState get(int register, int line) {
        return states[line - 1][register];
      }
    
      public virtual void setWritten(int register, int line) {
        get(register, line).written = true;
        get(register, line + 1).last_written = line;
      }
    
      public virtual void setRead(int register, int line) {
        get(register, line).read = true;
        get(register, get(register, line).last_written).read_count++;
        get(register, get(register, line).last_written).last_read = line;
      }
    
      public virtual void setLocalRead(int register, int line) {
        for(int r = 0; r <= register; r++) { UnluacAbort.Check();
          get(r, get(r, line).last_written).local = true;
        }
      }
    
      public virtual void setLocalWrite(int register_min, int register_max, int line) {
        for(int r = 0; r < register_min; r++) { UnluacAbort.Check();
          get(r, get(r, line).last_written).local = true;
        }
        for(int r = register_min; r <= register_max; r++) { UnluacAbort.Check();
          get(r, line).local = true;
        }
      }
    
      public virtual void setTemporaryRead(int register, int line) {
        for(int r = register; r < registers; r++) { UnluacAbort.Check();
          get(r, get(r, line).last_written).temporary = true;
        }
      }
    
      public virtual void setTemporaryWrite(int register_min, int register_max, int line) {
        for(int r = register_max + 1; r < registers; r++) { UnluacAbort.Check();
          get(r, get(r, line).last_written).temporary = true;
        }
        for(int r = register_min; r <= register_max; r++) { UnluacAbort.Check();
          get(r, line).temporary = true;
        }
      }
    
      public virtual void nextLine(int line) {
        if(line + 1 < lines) {
          for(int r = 0; r < registers; r++) { UnluacAbort.Check();
            if(get(r, line).last_written > get(r, line + 1).last_written) {
              get(r, line + 1).last_written = get(r, line).last_written;
            }
          }
        }
      }
    
      private int registers;
      private int lines;
      private RegisterState[][] states;
    
    }
  
    private static bool isConstantReference(Decompiler d, int value) {
      return d.function.header.extractor.is_k(value);
    }
  
    public static Declaration[] process(Decompiler d, int args, int registers) {
      Code code = d.code;
      RegisterStates states = new RegisterStates(registers, code.Length);
      bool[] skip = new bool[code.Length];
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        states.nextLine(line);
        if(skip[line - 1]) continue;
        int A = code.A(line);
        int B = code.B(line);
        int C = code.C(line);
        switch(code.op(line).id) {
          case OpId.MOVE:
            states.setWritten(A, line);
            states.setRead(B, line);
            if(A < B) {
              states.setLocalWrite(A, A, line);
            } else if(B < A) {
              states.setLocalRead(B, line);
            }
            break;
          case OpId.LOADK:
          case OpId.LOADBOOL:
          case OpId.GETUPVAL:
          case OpId.GETGLOBAL:
          case OpId.NEWTABLE:
          case OpId.NEWTABLE50:
            states.setWritten(A, line);
            break;
          case OpId.LOADNIL: {
            int maximum = B;
            int register = code.A(line); 
            while(register <= maximum) { UnluacAbort.Check();
              states.setWritten(register, line);
              register++;
            }
            break;
          }
          case OpId.LOADNIL52: {
            int maximum = A + B;
            int register = code.A(line); 
            while(register <= maximum) { UnluacAbort.Check();
              states.setWritten(register, line);
              register++;
            }
            break;
          }
          case OpId.GETTABLE:
            states.setWritten(A, line);
            if(!isConstantReference(d, code.B(line))) states.setRead(B, line);
            if(!isConstantReference(d, code.C(line))) states.setRead(C, line);
            break;
          case OpId.SETGLOBAL:
          case OpId.SETUPVAL:
            states.setRead(A, line);
            break;
          case OpId.SETTABLE:
          case OpId.ADD:
          case OpId.SUB:
          case OpId.MUL:
          case OpId.DIV:
          case OpId.MOD:
          case OpId.POW:
            states.setWritten(A, line);
            if(!isConstantReference(d, code.B(line))) states.setRead(B, line);
            if(!isConstantReference(d, code.C(line))) states.setRead(C, line);
            break;
          case OpId.SELF:
            states.setWritten(A, line);
            states.setWritten(A + 1, line);
            states.setRead(B, line);
            if(!isConstantReference(d, code.C(line))) states.setRead(C, line);
            break;
          case OpId.UNM:
          case OpId.NOT:
          case OpId.LEN:
            states.get(code.A(line), line).written = true;
            states.get(code.B(line), line).read = true;
            break;
          case OpId.CONCAT:
            states.setWritten(A, line);
            for(int register = B; register <= C; register++) { UnluacAbort.Check();
              states.setRead(register, line);
              states.setTemporaryRead(register, line);
            }
            break;
          case OpId.SETLIST:
            states.setTemporaryRead(A + 1, line);
            break;
          case OpId.JMP:
          case OpId.JMP52:
            break;
          case OpId.EQ:
          case OpId.LT:
          case OpId.LE:
            if(!isConstantReference(d, code.B(line))) states.setRead(B, line);
            if(!isConstantReference(d, code.C(line))) states.setRead(C, line);
            break;
          case OpId.TEST:
            states.setRead(A, line);
            break;
          case OpId.TESTSET:
            states.setWritten(A, line);
            states.setLocalWrite(A, A, line);
            states.setRead(B, line);
            break;
          case OpId.CLOSURE: {
            LFunction f = d.function.functions[code.Bx(line)];
            foreach(LUpvalue upvalue in f.upvalues) { UnluacAbort.Check();
              if(upvalue.instack) {
                states.setLocalRead(upvalue.idx, line);
              }
            }
            states.get(code.A(line), line).written = true;
            break;
          }
          case OpId.CALL:
          case OpId.TAILCALL: {
            if(code.op(line) != Op.TAILCALL) {
              if(C >= 2) {
                for(int register = A; register <= A + C - 2; register++) { UnluacAbort.Check();
                  states.setWritten(register, line);
                }
              }
            }
            for(int register = A; register <= A + B - 1; register++) { UnluacAbort.Check();
              states.setRead(register, line);
              states.setTemporaryRead(register, line);
            }
            if(C >= 2) {
              int nline = line + 1;
              int register = A + C - 2;
              while(register >= A && nline <= code.Length) { UnluacAbort.Check();
                if(code.op(nline) == Op.MOVE && code.B(nline) == register) {
                  states.setWritten(code.A(nline), nline);
                  states.setRead(code.B(nline), nline);
                  states.setLocalWrite(code.A(nline), code.A(nline), nline);
                  skip[nline - 1] = true;
                }
                register--;
                nline++;
              }
            }
            break;
          }
          case OpId.RETURN: {
            if(B == 0) B = registers - code.A(line) + 1;
            for(int register = A; register <= A + B - 2; register++) { UnluacAbort.Check();
              states.get(register, line).read = true;
            }
            break;
          }
          default:
            break;
        }
      }
  for(int register = 0; register < registers; register++) { UnluacAbort.Check();
        states.setWritten(register, 1);
      }
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        for(int register = 0; register < registers; register++) { UnluacAbort.Check();
          RegisterState s = states.get(register, line);
          if(s.written) {
            if(s.read_count >= 2 || (line >= 2 && s.read_count == 0)) {
              states.setLocalWrite(register, register, line);
            }
          }
        }
      }
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        for(int register = 0; register < registers; register++) { UnluacAbort.Check();
          RegisterState s = states.get(register, line);
          if(s.written && s.temporary) {
            List<int> ancestors = new List<int>();
            for(int read = 0; read < registers; read++) { UnluacAbort.Check();
              RegisterState r = states.get(read, line);
              if(r.read && !r.local) {
                ancestors.Add(read);
              }
            }
            int pline;
            for(pline = line - 1; pline >= 1; pline--) { UnluacAbort.Check();
              bool any_written = false;
              for(int pregister = 0; pregister < registers; pregister++) { UnluacAbort.Check();
                if(states.get(pregister, pline).written && ancestors.Contains(pregister)) {
                  any_written = true;
                  ancestors.Remove(pregister);
                }
              }
              if(!any_written) {
                break;
              }
              for(int pregister = 0; pregister < registers; pregister++) { UnluacAbort.Check();
                RegisterState a = states.get(pregister, pline); 
                if(a.read && !a.local) {
                  ancestors.Add(pregister);
                }
              }
            }
            foreach(int ancestor in ancestors) { UnluacAbort.Check();
              if(pline >= 1) {
                states.setLocalRead(ancestor, pline);
              }
            }
          }
        }
      }
      /*
      for(int register = 0; register < registers; register++) { UnluacAbort.Check();
        for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
          RegisterState s = states.get(register, line);
          if(s.written || line == 1) {
            Console.WriteLine("WRITE r:" + register + " l:" + line + " .. " + s.last_read);
            if(s.local) Console.WriteLine("  LOCAL");
            if(s.temporary) Console.WriteLine("  TEMPORARY");
            Console.WriteLine("  READ_COUNT " + s.read_count);
          }
        }
      }
      //*/
      List<Declaration> declList = new List<Declaration>(registers); 
      for(int register = 0; register < registers; register++) { UnluacAbort.Check();
        string id = "L";
        bool local = false;
        bool temporary = false;
        int read = 0;
        int written = 0;
        int start = 0;
        if(register < args) {
          local = true;
          id = "A";
        }
        bool is_arg = false;
        if(register == args) {
          switch(d.getVersion().varargtype.get()) {
          case Version.VarArgType.ARG:
          case Version.VarArgType.HYBRID:
            if((d.function.vararg & 1) != 0) {
              local = true;
              is_arg = true;
            }
            break;
          case Version.VarArgType.ELLIPSIS:
            break;
          }
        }
        if(!local && !temporary) {
          for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
            RegisterState state = states.get(register, line);
            if(state.local) {
              temporary = false;
              local = true;
            }
            if(state.temporary) {
              start = line + 1;
              temporary = true;
            }
            if(state.read) {
              written = 0; read++;
            }
            if(state.written) {
              if(written > 0 && read == 0) {
                temporary = false;
                local = true;
              }
              read = 0; written++;
            }
          }
        }
        if(!local && !temporary) {
          if(read >= 2 || read == 0 && written != 0) {
            local = true;
          }
        }
        if(local && temporary) {
          //throw new InvalidOperationException();
        }
        if(local) {
          string name;
          if(is_arg) {
            name = "arg";
          } else {
            name = id + register + "_" + lc++;
          }
          Declaration decl = new Declaration(name, start, code.Length + d.getVersion().outerblockscopeadjustment.get().Value);
          decl.register = register;
          declList.Add(decl);
        }
      }
      //DEBUG
      /*
      foreach(Declaration decl in declList) { UnluacAbort.Check();
        Console.WriteLine("decl: " + decl.name + " " + decl.begin + " " + decl.end);
      }*/
      return declList.ToArray();
    }
  
    // Java keeps this counter for the life of the JVM (one file per run); the port resets it per decompile.
    [ThreadStatic] internal static int lc;
  
    private VariableFinder() {}
  
  }
}
