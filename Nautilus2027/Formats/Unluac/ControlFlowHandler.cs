// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;

namespace Nautilus2027.Unluac
{
  public class ControlFlowHandler {
  
    public static bool verbose = Environment.GetEnvironmentVariable("UNLUAC_VERBOSE") == "1";
  
    internal class Branch : IComparable<Branch> {
    
      internal enum Type {
        comparison,
        test,
        testset,
        finalset,
        jump,
      }
    
      public Branch previous;
      public Branch next;
      public int line;
      public int line2;
      public int target;
      public Type type;
      public Condition cond;
      public int targetFirst;
      public int targetSecond;
      public bool inverseValue;
      public FinalSetCondition finalset;
    
      public Branch(int line, int line2, Type type, Condition cond, int targetFirst, int targetSecond, FinalSetCondition finalset) {
        this.line = line;
        this.line2 = line2;
        this.type = type;
        this.cond = cond;
        this.targetFirst = targetFirst;
        this.targetSecond = targetSecond;
        this.inverseValue = false;
        this.target = -1;
        this.finalset = finalset;
      }

      public int CompareTo(Branch other) => compareTo(other);

      public virtual int compareTo(Branch other) {
        return this.line - other.line;
      }
    }
  
    internal class State {
      public Decompiler d;
      public LFunction function;
      public Registers r;
      public Code code;
      public Branch begin_branch;
      public Branch end_branch;
      public Branch[] branches;
      public Branch[] setbranches;
      public List<List<Branch>> finalsetbranches;
      public bool[] reverse_targets;
      public bool[] reached;
      public int[] resolved;
      public bool[] labels;
      public List<Block> blocks;
    }
  
    public class Result {
    
      internal Result(State state) {
        blocks = state.blocks;
        labels = state.labels;
      }
    
      public List<Block> blocks;
      public bool[] labels;
    }
  
    public static Result process(Decompiler d, Registers r) {
      State state = new State();
      state.d = d;
      state.function = d.function;
      state.r = r;
      state.code = d.code;
      state.labels = new bool[d.code.Length + 1];
      find_reverse_targets(state);
      find_branches(state);
      if(verbose) dump_branches(state, "found");
      combine_branches(state);
      if(verbose) dump_branches(state, "combined");
      resolve_lines(state);
      initialize_blocks(state);
      find_fixed_blocks(state);
      find_while_loops(state, d.declList);
      find_repeat_loops(state);
      find_if_break(state, d.declList);
      find_set_blocks(state);
      find_pseudo_goto_statements(state, d.declList);
      find_do_blocks(state, d.declList);
      JavaUtil.StableSort(state.blocks);
      // DEBUG: print branches stuff
      /*
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        Console.WriteLine("Branch at " + b.line);
        Console.WriteLine("\tcondition: " + b.cond);
        b = b.next;
      }
      */
      return new Result(state);
    }
  
    private static void find_reverse_targets(State state) {
      Code code = state.code;
      bool[] reverse_targets = state.reverse_targets = new bool[state.code.Length + 1];
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        if(is_jmp(state, line)) {
          int target = code.target(line);
          if(target <= line) {
            reverse_targets[target] = true;
          }
        }
      }
    }
  
    private static void resolve_lines(State state) {
      int[] resolved = new int[state.code.Length + 1];
      JavaUtil.Fill(resolved, -1);
      for(int line = 1; line <= state.code.Length; line++) { UnluacAbort.Check();
        int r = line;
        Branch b = state.branches[line];
        while(b != null && b.type == Branch.Type.jump) { UnluacAbort.Check();
          if(resolved[r] >= 1) {
            r = resolved[r];
            break;
          } else if(resolved[r] == -2) {
            r = b.targetSecond;
            break;
          } else {
            resolved[r] = -2;
            r = b.targetSecond;
            b = state.branches[r];
          }
        }
        if(r == line && state.code.op(line) == Op.JMP52 && is_close(state, line)) {
          r = line + 1;
        }
        resolved[line] = r;
      }
      state.resolved = resolved;
    }
  
    private static int find_loadboolblock(State state, int target) {
      if(target < 1) {
        return -1;
      }
      int loadboolblock = -1;
      Op op = state.code.op(target);
      if(op == Op.LOADBOOL) {
        if(state.code.C(target) != 0) {
          loadboolblock = target;
        } else if(target - 1 >= 1 && state.code.op(target - 1) == Op.LOADBOOL && state.code.C(target - 1) != 0) {
          loadboolblock = target - 1;
        }
      } else if(op == Op.LFALSESKIP) {
        loadboolblock = target;
      } else if(target - 1 >= 1 && op == Op.LOADTRUE && state.code.op(target - 1) == Op.LFALSESKIP) {
        loadboolblock = target - 1;
      }
      return loadboolblock;
    }
  
    private static void handle_loadboolblock(State state, bool[] skip, int loadboolblock, Condition c, int line, int target) {
      bool loadboolvalue;
      Op op = state.code.op(target);
      if(op == Op.LOADBOOL) {
        loadboolvalue = state.code.B(target) != 0;
      } else if(op == Op.LFALSESKIP) {
        loadboolvalue = false;
      } else if(op == Op.LOADTRUE) {
        loadboolvalue = true;
      } else {
        throw new InvalidOperationException();
      }
      int final_line = -1;
      if(loadboolblock - 1 >= 1 && is_jmp(state, loadboolblock - 1)) {
        int boolskip_target = state.code.target(loadboolblock - 1);
        int boolskip_target_redirected = -1;
        if(is_jmp_raw(state, loadboolblock + 2)) {
          boolskip_target_redirected = state.code.target(loadboolblock + 2);
        }
        if(boolskip_target == loadboolblock + 2 || boolskip_target == boolskip_target_redirected) {
          skip[loadboolblock - 1] = true;
          final_line = loadboolblock - 2;
        }
      }
      bool inverse = false;
      if(loadboolvalue) {
        inverse = true;
        c = c.inverse();
      }
      bool constant = is_jmp(state, line);
      Branch b;
      int begin = line + 2;
    
      if(constant) {
        begin--;
        b = new Branch(line, line, Branch.Type.testset, c, begin, loadboolblock + 2, null);
      } else if(line + 2 == loadboolblock) {
        b = new Branch(loadboolblock, loadboolblock, Branch.Type.finalset, c, begin, loadboolblock + 2, null);
      } else {
        b = new Branch(line, line, Branch.Type.testset, c, begin, loadboolblock + 2, null);
      }
      b.target = state.code.A(loadboolblock);
      b.inverseValue = inverse;
      insert_branch(state, b);
    
      if(final_line != -1)
      {
        if(constant && final_line < begin) {
          final_line++;
        }
        FinalSetCondition finalc = new FinalSetCondition(final_line, b.target);
        Branch finalb = new Branch(final_line, final_line, Branch.Type.finalset, finalc, final_line, loadboolblock + 2, finalc);
        finalb.target = b.target;
        insert_branch(state, finalb);
        b.finalset = finalc;
      }
    }
  
    private static void handle_test(State state, bool[] skip, int line, Condition c, int target, bool invert) {
      Code code = state.code;
      int loadboolblock = find_loadboolblock(state, target);
      if(loadboolblock >= 1) {
        if(invert) c = c.inverse();
        handle_loadboolblock(state, skip, loadboolblock, c, line, target);
      } else {
        int ploadboolblock = target - 2 >= 1 ? find_loadboolblock(state, target - 2) : -1;
        if(ploadboolblock != -1 && ploadboolblock == target - 2 && code.A(target - 2) == c.register() && !has_statement(state, line + 2, target - 3)) {
          handle_testset(state, skip, line, c, target, c.register(), invert);
        } else {
          if(invert) c = c.inverse();
          Branch b = new Branch(line, line, Branch.Type.test, c, line + 2, target, null);
          b.target = code.A(line);
          if(invert) b.inverseValue = true;
          insert_branch(state, b);
        }
      }
      skip[line + 1] = true;
    }
  
    private static void handle_testset(State state, bool[] skip, int line, Condition c, int target, int register, bool invert) {
      if(state.r.isNoDebug && find_loadboolblock(state, target) == -1) {
        if(invert) c = c.inverse();
        Branch b0 = new Branch(line, line, Branch.Type.test, c, line + 2, target, null);
        b0.target = state.code.A(line);
        if(invert) b0.inverseValue = true;
        insert_branch(state, b0);
        skip[line + 1] = true;
        return;
      }
      Branch b = new Branch(line, line, Branch.Type.testset, c, line + 2, target, null);
      b.target = register;
      if(invert) b.inverseValue = true;
      skip[line + 1] = true;
      insert_branch(state, b);
      int final_line = target - 1;
      int branch_line;
      int loadboolblock = find_loadboolblock(state, target - 2);
      if(loadboolblock != -1 && state.code.A(loadboolblock) == register) {
        final_line = loadboolblock;
        if(loadboolblock - 2 >= 1 && is_jmp(state, loadboolblock - 1) &&
          (state.code.target(loadboolblock - 1) == target || is_jmp_raw(state, target) && state.code.target(loadboolblock - 1) == state.code.target(target))
        ) {
          final_line = loadboolblock - 2;
        }
        branch_line = final_line;
      } else {
        branch_line = Math.Max(final_line, line + 2);
      }
      FinalSetCondition finalc = new FinalSetCondition(final_line, register);
      Branch finalb = new Branch(branch_line, branch_line, Branch.Type.finalset, finalc, final_line, target, finalc);
      finalb.target = register;
      insert_branch(state, finalb);
      b.finalset = finalc;
    }
  
    private static void process_condition(State state, bool[] skip, int line, Condition c, bool invert) {
      int target = state.code.target(line + 1);
      if(invert) {
        c = c.inverse();
      }
      int loadboolblock = find_loadboolblock(state, target);
      if(loadboolblock >= 1) {
        handle_loadboolblock(state, skip, loadboolblock, c, line, target);
      } else {
        Branch b = new Branch(line, line, Branch.Type.comparison, c, line + 2, target, null);
        if(invert) {
          b.inverseValue = true;
        }
        insert_branch(state, b);
      }
      skip[line + 1] = true;
    }
  
    private static void find_branches(State state) {
      Code code = state.code;
      state.branches = new Branch[state.code.Length + 1];
      state.setbranches = new Branch[state.code.Length + 1];
      state.finalsetbranches = new List<List<Branch>>(state.code.Length + 1);
      for(int i = 0; i <= state.code.Length; i++) state.finalsetbranches.Add(null);
      bool[] skip = new bool[code.Length + 1];
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        if(!skip[line]) {
          switch(code.op(line).id) {
            case OpId.EQ: case OpId.LT: case OpId.LE: {
              BinaryCondition.Operator op = BinaryCondition.Operator.EQ;
              if(code.op(line) == Op.LT) op = BinaryCondition.Operator.LT;
              if(code.op(line) == Op.LE) op = BinaryCondition.Operator.LE;
              Condition.Operand left = new Condition.Operand(Condition.OperandType.RK, code.B(line));
              Condition.Operand right = new Condition.Operand(Condition.OperandType.RK, code.C(line));
              Condition c = new BinaryCondition(op, line, left, right);
              process_condition(state, skip, line, c, code.A(line) != 0);
              break;
            }
            case OpId.EQ54: case OpId.LT54: case OpId.LE54: {
              BinaryCondition.Operator op = BinaryCondition.Operator.EQ;
              if(code.op(line) == Op.LT54) op = BinaryCondition.Operator.LT;
              if(code.op(line) == Op.LE54) op = BinaryCondition.Operator.LE;
              Condition.Operand left = new Condition.Operand(Condition.OperandType.R, code.A(line));
              Condition.Operand right = new Condition.Operand(Condition.OperandType.R, code.B(line));
              Condition c = new BinaryCondition(op, line, left, right);
              process_condition(state, skip, line, c, code.k(line));
              break;
            }
            case OpId.EQK: {
              BinaryCondition.Operator op = BinaryCondition.Operator.EQ;
              Condition.Operand right = new Condition.Operand(Condition.OperandType.R, code.A(line));
              Condition.Operand left = new Condition.Operand(Condition.OperandType.K, code.B(line));
              Condition c = new BinaryCondition(op, line, left, right);
              process_condition(state, skip, line, c, code.k(line));
              break;
            }
            case OpId.EQI: case OpId.LTI: case OpId.LEI: case OpId.GTI: case OpId.GEI: {
              BinaryCondition.Operator op = BinaryCondition.Operator.EQ;
              if(code.op(line) == Op.LTI) op = BinaryCondition.Operator.LT;
              if(code.op(line) == Op.LEI) op = BinaryCondition.Operator.LE;
              if(code.op(line) == Op.GTI) op = BinaryCondition.Operator.GT;
              if(code.op(line) == Op.GEI) op = BinaryCondition.Operator.GE;
              Condition.OperandType operandType;
              if(code.C(line) != 0) {
                operandType = Condition.OperandType.F;
              } else {
                operandType = Condition.OperandType.I;
              }
              Condition.Operand left = new Condition.Operand(Condition.OperandType.R, code.A(line));
              Condition.Operand right = new Condition.Operand(operandType, code.sB(line));
              if(op == BinaryCondition.Operator.EQ) {
                Condition.Operand temp = left;
                left = right;
                right = temp;
              }
              Condition c = new BinaryCondition(op, line, left, right);
              process_condition(state, skip, line, c, code.k(line));
              break;
            }
            case OpId.TEST50: {
              Condition c = new TestCondition(line, code.B(line));
              int target = code.target(line + 1);
              if(code.A(line) == code.B(line)) {
                handle_test(state, skip, line, c, target, code.C(line) != 0);
              } else {
                handle_testset(state, skip, line, c, target, code.A(line), code.C(line) != 0);
              }
              break;
            }
            case OpId.TEST: {
              Condition c;
              int target = code.target(line + 1);
              c = new TestCondition(line, code.A(line));
              handle_test(state, skip, line, c, target, code.C(line) != 0);
              break;
            }
            case OpId.TEST54: {
              Condition c;
              int target = code.target(line + 1);
              c = new TestCondition(line, code.A(line));
              handle_test(state, skip, line, c, target, code.k(line));
              break;
            }
            case OpId.TESTSET: {
              Condition c = new TestCondition(line, code.B(line));
              int target = code.target(line + 1);
              handle_testset(state, skip, line, c, target, code.A(line), code.C(line) != 0);
              break;
            }
            case OpId.TESTSET54: {
              Condition c = new TestCondition(line, code.B(line));
              int target = code.target(line + 1);
              handle_testset(state, skip, line, c, target, code.A(line), code.k(line));
              break;
            }
            case OpId.JMP: case OpId.JMP52: case OpId.JMP54: {
              if(is_if_false(state, line)) {
                // Nautilus: `if false then` compiles to a bare jump over code nothing else reaches; give it a
                // constant-false condition so it is structured as an if (the original made a pseudo-goto of it)
                int target = code.target(line);
                Branch b = new Branch(line, line, Branch.Type.comparison, new ConstantCondition(-1, false), line + 1, target, null);
                // if c then A end if false then B else C end: the jump of `if false` absorbs the earlier if's pending
                // false exit, so c's test jumps straight to C. Nothing else reaches C, so send that test to the jump
                // (only with an else part: the dead code ends with the skip over it, and C is reached by nothing else)
                if(target > line && code.op(target - 1) == Op.JMP && code.target(target - 1) > target) {
                  for(int q = 1; q < line; q++) { UnluacAbort.Check();
                    Branch e = state.branches[q];
                    if(e != null && (e.type == Branch.Type.comparison || e.type == Branch.Type.test)
                       && e.targetSecond == target && e.targetFirst <= line) {
                      e.targetSecond = line;
                    }
                  }
                }
                insert_branch(state, b);
                break;
              }
              if(is_jmp(state, line)) {
                int target = code.target(line);
                int loadboolblock = find_loadboolblock(state, target);
                if(loadboolblock >= 1) {
                  handle_loadboolblock(state, skip, loadboolblock, new ConstantCondition(-1, false), line, target);
                } else {
                  Branch b = new Branch(line, line, Branch.Type.jump, null, target, target, null);
                  insert_branch(state, b);
                }
              }
              break;
            }
            default:
              break;
          }
        }
      }
      unthread_breaks(state);
      link_branches(state);
    }

    private static readonly bool noUnthread = Environment.GetEnvironmentVariable("UNLUAC_NO_UNTHREAD") == "1"; // for testing

    // Nautilus: if c then A else break end compiles the break as a jump after A's skip over the else; Lua then
    // merges the test's false exit into that jump (luaK_jump absorbs pending jumps), so the test leaps straight to the
    // loop exit and the break is left unreachable. One such level is structured fine; nested ones
    // (if a then if b then X else break end else break end) came back as invalid code. Send each test back to its own
    // unreachable break, innermost first, so the code reads as it was written.
    private static void unthread_breaks(State state) {
      if(noUnthread) return;
      // a caller can turn this off for one function by naming its source "=nounthread" (the source is never printed)
      string marker = state.function.name != null ? (state.function.name.value ?? "").TrimEnd('\0') : "";
      if(marker == "=nounthread") return;
      // "=unthreadall": every dead break is claimed, also a single one and plain break jumps (tried on functions that fail)
      bool all = marker == "=unthreadall";
      Code code = state.code;
      if(state.reached == null) state.reached = reached_lines(state);
      var tests = new List<Branch>();
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        Branch b = state.branches[line];
        if(b != null && (b.type == Branch.Type.comparison || b.type == Branch.Type.test) && b.targetSecond > b.line + 2)
          tests.Add(b);
      }
      tests.Sort((x, y) => y.line.CompareTo(x.line));
      bool[] claimed = new bool[code.Length + 2];
      bool[] loopHead = new bool[code.Length + 2];
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        OpId op = code.op(line).id;
        if((op == OpId.JMP || op == OpId.FORLOOP) && code.target(line) <= line && code.target(line) >= 1) loopHead[code.target(line)] = true;
      }
      // (a single else-break per exit is structured fine as it is: only nested ones need this)
      var deadBreaks = new Dictionary<int, int>();
      for(int d = 2; d <= code.Length; d++)
        if(code.op(d) == Op.JMP && !state.reached[d] && code.target(d) > d && code.op(d - 1) == Op.JMP && code.target(d - 1) < d - 1) {
          deadBreaks.TryGetValue(code.target(d), out int c0);
          deadBreaks[code.target(d)] = c0 + 1;
        }
      // (or one, inside an if whose own test was threaded back to the loop head: if a then if b then X else break end end)
      var backTests = new List<(int line, int head, int end)>();
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        Branch b0 = state.branches[line];
        if(b0 != null && (b0.type == Branch.Type.comparison || b0.type == Branch.Type.test) && b0.targetSecond < b0.line) {
          int head = b0.targetSecond, end = -1;   // the loop it threads back into ends at the last jump back to its head
          for(int q = line + 1; q <= code.Length; q++)
            if(code.op(q) == Op.JMP && code.target(q) == head) end = q;
          backTests.Add((line, head, end));
        }
      }
      foreach(Branch b in tests) { UnluacAbort.Check();
        int T = b.targetSecond;
        if(!deadBreaks.TryGetValue(T, out int nb)) continue;
        if(nb < 2 && !all && !backTests.Exists(x => x.line < b.line && T > x.end && b.line < x.end)) continue;
        for(int d = b.line + 2; d < T && d <= code.Length; d++) { UnluacAbort.Check();
          if(code.op(d) == Op.JMP && !state.reached[d] && !claimed[d] && code.target(d) == T
             && code.op(d - 1) == Op.JMP && code.target(d - 1) < d - 1) {
            if(verbose) Console.Error.WriteLine("unthread " + b.line + ": " + T + " -> " + d);
            b.targetSecond = d;
            claimed[d] = true;
            // the then part's skip over the else was threaded back to the loop head too: it really lands after the
            // break, on the jump that leads there
            Branch skip = state.branches[d - 1];
            if(skip != null && skip.type == Branch.Type.jump && d + 1 <= code.Length && code.op(d + 1) == Op.JMP
               && code.target(d + 1) == code.target(d - 1)) {
              skip.targetFirst = d + 1;
              skip.targetSecond = d + 1;
            }
            // the other tests of the same condition (if a and b.x == c then) share that else: back to the statement start
            // (or the loop head: tests right after it are the while condition, whose exit is the loop's own)
            for(int q = b.line - 1; q >= 1; q--) { UnluacAbort.Check();
              if(loopHead[q + 1]) break;
              OpId op = code.op(q).id;
              if(op == OpId.SETGLOBAL || op == OpId.SETTABLE || op == OpId.SETUPVAL || op == OpId.SETLIST || op == OpId.RETURN
                 || op == OpId.TAILCALL || op == OpId.FORPREP || op == OpId.FORLOOP || op == OpId.TFORLOOP || op == OpId.CLOSE
                 || (op == OpId.CALL && code.C(q) == 1) || (op == OpId.MOVE && code.B(q) > code.A(q))
                 || (op == OpId.JMP && code.target(q) <= q)) break;
              if(loopHead[q]) break;
              Branch b2 = state.branches[q];
              if(b2 != null && (b2.type == Branch.Type.comparison || b2.type == Branch.Type.test) && b2.targetSecond == T) {
                // (an enclosing if has a break of its own further on: leave it to claim that one)
                bool own = false;
                for(int d2 = d + 1; d2 < T && d2 <= code.Length; d2++)
                  if(code.op(d2) == Op.JMP && !state.reached[d2] && !claimed[d2] && code.target(d2) == T
                     && code.op(d2 - 1) == Op.JMP && code.target(d2 - 1) < d2 - 1) { own = true; break; }
                if(own) break;
                b2.targetSecond = d;
              }
            }
            break;
          }
        }
      }
          // forced: a plain break inside a while-true loop whose exit is a dead jump straight after the loop's back jump
      // (if c then ...; break end, threaded to where that dead jump goes) is sent to the dead jump, the loop's own exit
      if(all) {
        for(int d = 2; d <= code.Length; d++) { UnluacAbort.Check();
          // (the exit may itself be threaded back to an outer loop's head)
          if(!(code.op(d) == Op.JMP && !state.reached[d] && code.target(d) != d + 1 && code.op(d - 1) == Op.JMP && code.target(d - 1) < d - 1)) continue;
          int T = code.target(d), head = code.target(d - 1);
          if(T >= head && T <= d) continue;
          for(int line = head; line < d - 1; line++) { UnluacAbort.Check();
            Branch j = state.branches[line];
            if(j != null && j.type == Branch.Type.jump && j.targetFirst == T) {
              if(verbose) Console.Error.WriteLine("unthread break " + line + ": " + T + " -> " + d);
              j.targetFirst = d;
              j.targetSecond = d;
            }
          }
        }
      }
}
  
    private static void dump_branches(State state, string what) {
      Console.Error.WriteLine("branches " + what + ":");
      for(Branch b = state.begin_branch; b != null; b = b.next)
        Console.Error.WriteLine("  " + b.type + " line " + b.line + "-" + b.line2 + " first " + b.targetFirst + " second " + b.targetSecond
          + " reg " + b.target + " inv " + b.inverseValue + " cond " + (b.cond == null ? "-" : b.cond.GetType().Name) + (b.finalset != null ? " finalset" : ""));
    }

    private static bool[] reached_lines(State state) {
      Code code = state.code;
      bool[] reached = new bool[code.Length + 2];
      reached[1] = true;
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        switch(code.op(line).id) {
          case OpId.JMP: reached[Math.Clamp(code.target(line), 0, code.Length + 1)] = true; break;
          case OpId.EQ: case OpId.LT: case OpId.LE: case OpId.TEST: case OpId.TESTSET:
            reached[line + 1] = true; if(line + 2 <= code.Length) reached[line + 2] = true; break;
          case OpId.LOADBOOL:
            if(code.C(line) != 0) { if(line + 2 <= code.Length) reached[line + 2] = true; } else reached[line + 1] = true;
            break;
          case OpId.FORLOOP: case OpId.FORPREP:
            reached[Math.Clamp(code.target(line), 0, code.Length + 1)] = true;
            if(code.op(line) == Op.FORLOOP) reached[line + 1] = true;
            break;
          case OpId.TFORLOOP: reached[line + 1] = true; if(line + 2 <= code.Length) reached[line + 2] = true; break;
          case OpId.RETURN: case OpId.TAILCALL: break;
          default: reached[line + 1] = true; break;
        }
      }
      return reached;
    }

    // Nautilus: a reachable Lua 5.1 JMP whose next line nothing reaches is `if false then` (luaK_goiftrue emits a
    // plain jump for a false constant). Skips over a loop tail are breaks; the skip over an else after a return or
    // break is itself unreachable.
    private static readonly bool noIfFalse = Environment.GetEnvironmentVariable("UNLUAC_NO_IFFALSE") == "1"; // for testing

    private static bool is_if_false(State state, int line) {
      Code code = state.code;
      if(noIfFalse) return false;
      if(code.op(line) != Op.JMP) return false;
      if(state.reached == null) state.reached = reached_lines(state);
      int target = code.target(line);
      if(target == line + 1 || target < 1 || target > code.Length + 1) return false;
      if(!state.reached[line] || line + 1 > code.Length || state.reached[line + 1]) return false;
      int end = target;
      if(target < line) {
        // at the end of a while body the jump is threaded back to the loop start, like any test's would be; the
        // body then ends at the loop's own back jump, a later jump to the same start
        end = -1;
        for(int q = line + 1; q <= code.Length; q++)
          if(code.op(q) == Op.JMP && code.target(q) == target) end = q;
        if(end < 0) return false;
      }
      if(line > 1) {
        OpId prev = code.op(line - 1).id;
        if(prev == OpId.EQ || prev == OpId.LT || prev == OpId.LE || prev == OpId.TEST || prev == OpId.TESTSET) return false;
      }
      if(end == line + 2 && code.op(line + 1) == Op.JMP) return false; // else break end, its break threaded away
      for(int q = line + 1; q <= Math.Min(end + 1, code.Length); q++)
        if(code.op(q) == Op.LOADBOOL && code.C(q) != 0
           && (q <= line + 2 || q >= end - 2 || Environment.GetEnvironmentVariable("UNLUAC_NO_DEADLOOP") == "1")) return false;     // x = c and true or y: a boolean being made
      OpId tail = code.op(end - 1).id;
      // the dead part may itself end with a loop (its back jump stays inside); a jump back before it is a loop around it
      if(tail == OpId.FORLOOP && (code.target(end - 1) <= line || Environment.GetEnvironmentVariable("UNLUAC_NO_DEADLOOP") == "1")) return false;
      if(tail == OpId.JMP && code.target(end - 1) <= end - 1 && (code.target(end - 1) <= line || Environment.GetEnvironmentVariable("UNLUAC_NO_DEADLOOP") == "1")) return false;
      // a dead then part is self-contained: nothing outside jumps into it, nothing inside jumps back before it
      for(int q = 1; q <= code.Length; q++) { UnluacAbort.Check();
        if(q == line) continue;
        bool inside = q > line && q < end;
        foreach(int s in successors(state, q)) { UnluacAbort.Check();
          if(!inside && s > line && s < end) return false;
          if(inside && s <= line) return false;
        }
      }
      return true;
    }

    private static bool straight_line(State state, int from, int to) {
      for(int q = from; q < to; q++) { UnluacAbort.Check();
        OpId id = state.code.op(q).id;
        if(id == OpId.JMP || id == OpId.EQ || id == OpId.LT || id == OpId.LE || id == OpId.TEST || id == OpId.TESTSET
           || id == OpId.LOADBOOL || id == OpId.RETURN || id == OpId.TAILCALL || id == OpId.FORLOOP || id == OpId.FORPREP
           || id == OpId.TFORLOOP || id == OpId.CLOSURE) return false;
      }
      return true;
    }

    private static List<int> successors(State state, int line) {
      Code code = state.code;
      var r = new List<int>();
      switch(code.op(line).id) {
        case OpId.JMP: r.Add(code.target(line)); break;
        case OpId.EQ: case OpId.LT: case OpId.LE: case OpId.TEST: case OpId.TESTSET: r.Add(line + 1); r.Add(line + 2); break;
        case OpId.LOADBOOL: r.Add(code.C(line) != 0 ? line + 2 : line + 1); break;
        case OpId.FORLOOP: r.Add(code.target(line)); r.Add(line + 1); break;
        case OpId.FORPREP: r.Add(code.target(line)); break;
        case OpId.TFORLOOP: r.Add(line + 1); r.Add(line + 2); break;
        case OpId.RETURN: case OpId.TAILCALL: break;
        default: r.Add(line + 1); break;
      }
      return r;
    }

    private static void combine_branches(State state) {
      Branch b;
    
      b = state.end_branch;
      while(b != null) { UnluacAbort.Check();
        b = combine_left(state, b).previous;
      }
      // Nautilus: x = x and (A or B) or K tests x in place first: when x is false it jumps straight to the final
      // `or K`. The chain after it is merged into one `(A or B) or K` expression, but the leading test was left
      // behind as an empty `if x then end`. Fold it in: X or K with that test becomes (x and X) or K.
      for(b = state.begin_branch; b != null; b = b.next) { UnluacAbort.Check();
        if(b.type != Branch.Type.test) continue;
        Branch n = b.next;
        while(n != null && !(n.type == Branch.Type.finalset && n.line == b.targetFirst) && n.line <= b.targetSecond) n = n.next;
        // the chain may also start a few loads later (x and (t.k > 0 and y or z) or w): the very next branch, with
        // nothing but straight-line code from the test's fall-through to it
        if((n == null || n.type != Branch.Type.finalset || n.line != b.targetFirst) && b.next != null && b.next.type == Branch.Type.finalset
           && b.next.line > b.targetFirst && b.next.line <= b.targetSecond && straight_line(state, b.targetFirst, b.next.line)
           && !state.r.isNoDebug && b.target >= 0 && !state.r.isLocal(b.target, b.targetFirst) && !state.r.isLocal(b.target, b.next.line)
           && Environment.GetEnvironmentVariable("UNLUAC_NO_FOLDLOAD") != "1") n = b.next;
        if(!b.inverseValue && b.cond is TestCondition && n != null
           && n.type == Branch.Type.finalset && split_last_or(n.cond, out Condition prefix, out Condition last)
           && b.target == n.target && n.line >= b.targetFirst && b.targetSecond == n.targetFirst) {
          Condition c = new OrCondition(new AndCondition(b.cond, prefix), last);
          Branch bn = new Branch(b.line, n.line2, Branch.Type.finalset, c, n.targetFirst, n.targetSecond, n.finalset);
          bn.target = n.target;
          replace_branch(state, b, n, bn);
          b = bn;
        }
      }
    }
  
    // a or b or ... or K with K the final set: prefix (a or b or ...) and last K
    private static bool split_last_or(Condition c, out Condition prefix, out Condition last) {
      prefix = null; last = null;
      if(c is OrCondition o) {
        if(o.Right is FinalSetCondition) { prefix = o.Left; last = o.Right; return true; }
        if(split_last_or(o.Right, out Condition p2, out Condition l2)) { prefix = new OrCondition(o.Left, p2); last = l2; return true; }
      }
      return false;
    }

    private static void initialize_blocks(State state) {
      state.blocks = new List<Block>();
    }
  
    private static void find_fixed_blocks(State state) {
      List<Block> blocks = state.blocks;
      Registers r = state.r;
      Code code = state.code;
      Op tforTarget = state.function.header.version.tfortarget.get();
      Op forTarget = state.function.header.version.fortarget.get();
      blocks.Add(new OuterBlock(state.function, state.code.Length));
    
      bool[] loop = new bool[state.code.Length + 1];
    
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(b.type == Branch.Type.jump) {
          int line = b.line;
          int target = b.targetFirst;
          if(code.op(target) == tforTarget && !loop[target]) {
            loop[target] = true;
            int A = code.A(target);
            int C = code.C(target);
            if(C == 0) throw new InvalidOperationException();
            remove_branch(state, state.branches[line]);
            if(state.branches[target + 1] != null) {
              remove_branch(state, state.branches[target + 1]);
            }
          
            bool forvarClose = false;
            bool innerClose = false;
            int close = target - 1;
            if(close >= line + 1 && is_close(state, close) && get_close_value(state, close) == A + 3) {
              forvarClose = true;
              close--;
            }
            if(close >= line + 1 && is_close(state, close) && get_close_value(state, close) <= A + 3 + C) {
              innerClose = true;
            }
          
            TForBlock block = TForBlock.make51(state.function, line + 1, target + 2, A, C, forvarClose, innerClose);
            block.handleVariableDeclarations(r);
            blocks.Add(block);
          } else if(code.op(target) == forTarget && !loop[target]) {
            loop[target] = true;
            int A = code.A(target);
          
            ForBlock block = new ForBlock50(
              state.function, line + 1, target + 1, A,
              get_close_type(state, target - 1), target - 1
            );
          
            block.handleVariableDeclarations(r);
          
            blocks.Add(block);
            remove_branch(state, b);
          }
        }
        b = b.next;
      }
    
      for(int line = 1; line <= code.Length; line++) { UnluacAbort.Check();
        switch(code.op(line).id) {
          case OpId.FORPREP:
          case OpId.FORPREP54: {
          
            int A = code.A(line);
            int target = code.target(line);
            int begin = line + 1;
            int end = target + 1;
          
            bool forvarPreClose = false;
            bool forvarPostClose = false;
            int closeLine = target - 1;
            if(closeLine >= line + 1 && is_close(state, closeLine) && get_close_value(state, closeLine) == A + 3) {
              forvarPreClose = true;
              closeLine--;
            } else if(end <= code.Length && is_close(state, end) && get_close_value(state, end) == A + 3) {
              forvarPostClose = true;
            }
          
            ForBlock block = new ForBlock51(
              state.function, begin, end, A,
              get_close_type(state, closeLine), closeLine, forvarPreClose, forvarPostClose
            );
          
            block.handleVariableDeclarations(r);
            blocks.Add(block);
            break;
          }
          case OpId.TFORPREP: {
            int target = code.target(line);
            int A = code.A(target);
            int C = code.C(target);
          
            bool innerClose = false;
            int close = target - 1;
            if(close >= line + 1 && is_close(state, close) && get_close_value(state, close) == A + 3 + C) {
              innerClose = true;
            }
          
            TForBlock block = TForBlock.make50(state.function, line + 1, target + 2, A, C + 1, innerClose);
            block.handleVariableDeclarations(r);
            blocks.Add(block);
            remove_branch(state, state.branches[target + 1]);
            break;
          }
          case OpId.TFORPREP54: {
            int target = code.target(line);
            int A = code.A(line);
            int C = code.C(target);
          
            bool forvarClose = false;
            int close = target - 1;
            if(close >= line + 1 && is_close(state, close) && get_close_value(state, close) == A + 4) {
              forvarClose = true;
              close--;
            }
          
            TForBlock block = TForBlock.make54(state.function, line + 1, target + 2, A, C, forvarClose);
            block.handleVariableDeclarations(r);
            blocks.Add(block);
            break;
          }
          default:
            break;
        }
      }
    }
  
    private static void unredirect(State state, int begin, int end, int line, int target) {
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(b.line >= begin && b.line < end && b.targetSecond == target) {
          if(b.type == Branch.Type.finalset) {
            b.targetFirst = line - 1;
            b.targetSecond = line;
            if(b.finalset != null) {
              b.finalset.line = line - 1;
            }
          } else {
            b.targetSecond = line;
            if(b.targetFirst == target) {
              b.targetFirst = line;
            }
          }
        }
        b = b.next;
      }
    }
  
    private static void find_while_loops(State state, Declaration[] declList) {
      List<Block> blocks = state.blocks;
      Branch j = state.end_branch;
      while(j != null) { UnluacAbort.Check();
        if(j.type == Branch.Type.jump && j.targetFirst <= j.line && !splits_decl(j.targetFirst, j.targetFirst, j.line + 1, declList)) {
          int line = j.targetFirst;
          int loopback = line;
          int end = j.line + 1;
          Branch b = state.begin_branch;
          int extent = -1;
          while(b != null) { UnluacAbort.Check();
            if(is_conditional(b) && b.line >= loopback && b.line < j.line && state.resolved[b.targetSecond] == state.resolved[end] && extent <= b.line) {
              break;
            }
            if(b.line >= loopback) {
              extent = Math.Max(extent, b.targetSecond);
            }
            b = b.next;
          }
          if(b != null) {
            bool reverse = state.reverse_targets[loopback];
            state.reverse_targets[loopback] = false;
            if(has_statement(state, loopback, b.line - 1)) {
              b = null;
            }
            state.reverse_targets[loopback] = reverse;
          }
          if(state.function.header.version.whileformat.get() == Version.WhileFormat.BOTTOM_CONDITION) {
            b = null; // while loop aren't this style
          }
          Block loop = null;
          if(b != null) {
            b.targetSecond = end;
            remove_branch(state, b);
            //Console.Error.WriteLine("while " + b.targetFirst + " " + b.targetSecond);
            loop = new WhileBlock51(
              state.function, b.cond, b.targetFirst, b.targetSecond, loopback,
              get_close_type(state, end - 2), end - 2
            );
            unredirect(state, loopback, end, j.line, loopback);
          }
          if(loop == null && j.line - 5 >= 1 && state.code.op(j.line - 3) == Op.CLOSE
            && is_jmp_raw(state, j.line - 2) && state.code.target(j.line - 2) == end
            && state.code.op(j.line - 1) == Op.CLOSE
          ) {
            b = j.previous;
            while(b != null && !(is_conditional(b) && b.line2 == j.line - 5)) { UnluacAbort.Check();
              b = b.previous;
            }
            if(b != null) {
              Branch skip = state.branches[j.line - 2];
              if(skip == null) throw new InvalidOperationException();
              int scopeEnd = j.line - 3;
              if(state.function.header.version.closeinscope.get().Value) {
                scopeEnd = j.line - 2;
              }
              // TODO: make this work better with new close system
              loop = new RepeatBlock(
                state.function, b.cond, j.targetFirst, j.line + 1,
                CloseType.NONE, -1,
                true, scopeEnd
              );
              remove_branch(state, b);
              remove_branch(state, skip);
            }
          }
          if(loop == null) {
            bool repeat = false;
            if(state.function.header.version.whileformat.get() == Version.WhileFormat.BOTTOM_CONDITION) {
              repeat = true;
              if(loopback - 1 >= 1 && state.branches[loopback - 1] != null) {
                Branch head = state.branches[loopback - 1];
                if(head.type == Branch.Type.jump && head.targetFirst == j.line) {
                  remove_branch(state, head);
                  repeat = false;
                }
              }
            }
            loop = new AlwaysLoop(state.function, loopback, end, get_close_type(state, end - 2), end - 2, repeat);
            unredirect(state, loopback, end, j.line, loopback);
          }
          remove_branch(state, j);
          blocks.Add(loop);
        }
        j = j.previous;
      }
    }
  
    private static void find_repeat_loops(State state) {
      List<Block> blocks = state.blocks;
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(is_conditional(b)) {
          if(b.targetSecond < b.targetFirst) {
            Block block = null;
            if(state.function.header.version.whileformat.get() == Version.WhileFormat.BOTTOM_CONDITION) {
              int head = b.targetSecond - 1;
              if(head >= 1 && state.branches[head] != null && state.branches[head].type == Branch.Type.jump) {
                Branch headb = state.branches[head];
                if(headb.targetSecond <= b.line) {
                  if(has_statement(state, headb.targetSecond, b.line - 1)) {
                    headb = null;
                  }
                  if(headb != null) {
                    block = new WhileBlock50(
                      state.function, b.cond.inverse(), head + 1, b.targetFirst, headb.targetFirst,
                      get_close_type(state, headb.targetFirst - 1), headb.targetFirst - 1
                    );
                    remove_branch(state, headb);
                    unredirect(state, 1, headb.line, headb.line, headb.targetSecond);
                  }
                }
              }
            }
            if(block == null) {
              if(state.function.header.version.extendedrepeatscope.get()) {
                int statementLine = b.line - 1;
                while(statementLine >= 1 && !is_statement(state, statementLine)) { UnluacAbort.Check();
                  statementLine--;
                }
                block = new RepeatBlock(
                  state.function, b.cond, b.targetSecond, b.targetFirst,
                  get_close_type(state, statementLine), statementLine,
                  true, statementLine
                );
              } else if(state.function.header.version.closesemantics.get() == Version.CloseSemantics.JUMP) {
                block = new RepeatBlock(
                  state.function, b.cond, b.targetSecond, b.targetFirst,
                  get_close_type(state, b.targetFirst), b.targetFirst,
                  false, -1
                );
              } else {
                block = new RepeatBlock(
                  state.function, b.cond, b.targetSecond, b.targetFirst,
                  CloseType.NONE, -1,
                  false, -1
                );
              }
            }
            remove_branch(state, b);
            blocks.Add(block);
          }
        }
        b = b.next;
      }
    }
  
    private static bool splits_decl(int line, int begin, int end, Declaration[] declList) {
      foreach(Declaration decl in declList) { UnluacAbort.Check();
        if(decl.isSplitBy(line, begin, end)) {
          return true;
        }
      }
      return false;
    }
  
    private static int stack_reach(State state, Stack<Branch> stack) {
      for(int i = 0; i < stack.Count; i++) { UnluacAbort.Check();
        Branch b = stack.peek(i);
        Block breakable = enclosing_breakable_block(state, b.line);
        if(breakable != null && breakable.end == b.targetSecond) {
          // next
        } else {
          return b.targetSecond;
        }
      }
      return int.MaxValue;
    }
  
    private static Block resolve_if_stack(State state, Stack<Branch> stack, int line) {
      Block block = null;
      if(!stack.isEmpty() && stack_reach(state, stack) <= line) {
        Branch top = stack.pop();
        int literalEnd = state.code.target(top.targetFirst - 1);
        if(state.function.header.version.useifbreakrewrite.get() && state.function.header.version.usegoto.get() && top.targetFirst + 1 == top.targetSecond && is_jmp(state, top.targetFirst)) {
          // If this were actually an if statement, it would have been rewritten. It hasn't been, so it isn't...
          block = new IfThenEndBlock(state.function, state.r, top.cond.inverse(), top.targetFirst - 1, top.targetFirst - 1);
          block.addStatement(new Goto(state.function, top.targetFirst - 1, top.targetSecond));
          state.labels[top.targetSecond] = true;
        } else {
          block = new IfThenEndBlock(
            state.function, state.r, top.cond, top.targetFirst, top.targetSecond,
            get_close_type(state, top.targetSecond - 1), top.targetSecond - 1,
            literalEnd != top.targetSecond
          );
        }
        state.blocks.Add(block);
        remove_branch(state, top);
      }
      return block;
    }
  
    private static void resolve_else(State state, Stack<Branch> stack, Stack<Branch> hanging, Stack<ElseEndBlock> elseStack, Branch top, Branch b, int tailTargetSecond) {
      while(!elseStack.isEmpty() && elseStack.peek().end == tailTargetSecond && elseStack.peek().begin >= top.targetFirst) { UnluacAbort.Check();
        elseStack.pop().end = b.line;
      }
    
      Stack<Branch> replace = new Stack<Branch>();
      while(!hanging.isEmpty() && hanging.peek().targetSecond == tailTargetSecond && hanging.peek().line > top.line) { UnluacAbort.Check();
        Branch hanger = hanging.pop();
        hanger.targetSecond = b.line;
        Block breakable = enclosing_breakable_block(state, hanger.line);
        if(breakable != null && hanger.targetSecond >= breakable.end) {
          replace.push(hanger);
        } else {
          stack.push(hanger);
          Block if_block = resolve_if_stack(state, stack, b.line);
          if(if_block == null) throw new InvalidOperationException();
        }
      }
      while(!replace.isEmpty()) { UnluacAbort.Check();
        hanging.push(replace.pop());
      }
    
      unredirect_finalsets(state, tailTargetSecond, b.line, top.targetFirst);
    
      Stack<Branch> restore = new Stack<Branch>();
      while(!stack.isEmpty() && stack.peek().line > top.line && stack.peek().targetSecond == b.targetSecond) { UnluacAbort.Check();
        stack.peek().targetSecond = b.line;
        restore.push(stack.pop());
      }
      while(!restore.isEmpty()) { UnluacAbort.Check();
        stack.push(restore.pop());
      }
    
      b.targetSecond = tailTargetSecond;
      state.blocks.Add(new IfThenElseBlock(
        state.function, top.cond, top.targetFirst, top.targetSecond, b.targetSecond,
        get_close_type(state, top.targetSecond - 2), top.targetSecond - 2
      ));
      ElseEndBlock elseBlock = new ElseEndBlock(
        state.function, top.targetSecond, b.targetSecond,
        get_close_type(state, b.targetSecond - 1), b.targetSecond - 1
      );
      state.blocks.Add(elseBlock);
      elseStack.push(elseBlock);
      remove_branch(state, b);
    }
  
    private static bool is_hanger_resolvable(State state, Declaration[] declList, Branch hanging, Branch resolver) {
      if(
        hanging.targetSecond == resolver.targetFirst
        && enclosing_block(state, hanging.line) == enclosing_block(state, resolver.line)
        && !splits_decl(hanging.line, hanging.targetFirst, resolver.line, declList)
        && !(
          state.function.header.version.useifbreakrewrite.get()
          && hanging.targetFirst == resolver.line - 1
          && is_jmp(state, resolver.line - 1)
        )
      ) {
        return true;
      }
      return false;
    }
  
    private static bool is_hanger_resolvable(State state, Declaration[] declList, Branch hanging, Stack<Branch> resolvers) {
      for(int i = 0; i < resolvers.Count; i++) { UnluacAbort.Check();
        if(is_hanger_resolvable(state, declList, hanging, resolvers.peek(i))) {
          return true;
        }
      }
      return false;
    }
  
    private static void resolve_hanger(State state, Declaration[] declList, Stack<Branch> stack, Branch hanger, Branch b) {
      hanger.targetSecond = b.line;
      stack.push(hanger);
      Block if_block = resolve_if_stack(state, stack, b.line);
      if(if_block == null) throw new InvalidOperationException();
    }
  
    private static void resolve_hangers(State state, Declaration[] declList, Stack<Branch> stack, Stack<Branch> hanging, Branch b) {
      while(!hanging.isEmpty() && is_hanger_resolvable(state, declList, hanging.peek(), b)) { UnluacAbort.Check();
        resolve_hanger(state, declList, stack, hanging.pop(), b);
      }
    }
  
    // Nautilus: a jump that leaves the then-part of a still-open outer if for somewhere other than where that if's own
    // else-skip goes is not the else-skip of the inner if (an inner else-skip is threaded to the outer one's target);
    // it is a jump out (a break from an invisible "repeat ... until true", printed later as a pseudo-goto).
    private static bool escapes_outer_if(State state, Stack<Branch> stack, Branch b) {
      if(Environment.GetEnvironmentVariable("UNLUAC_NO_ESCAPE") == "1") return false;
      for(int i = 1; i < stack.Count; i++) { UnluacAbort.Check();
        Branch o = stack.peek(i);
        if(o.targetSecond <= b.line || o.targetSecond >= b.targetSecond) continue;
        int j = o.targetSecond - 1;
        Branch oj = j >= 1 && j < state.branches.Length ? state.branches[j] : null;
        if(oj != null && oj.type == Branch.Type.jump && state.resolved[oj.targetFirst] == state.resolved[b.targetFirst]) continue;
        if(Environment.GetEnvironmentVariable("UNLUAC_VERBOSE") == "1") Console.Error.WriteLine($"escape: jmp {b.line}->{b.targetFirst} (second {b.targetSecond}) leaves if at {o.line} (then ends {o.targetSecond}; {(oj == null ? "no jump" : oj.type + "->" + oj.targetFirst)})");
        return true;
      }
      return false;
    }

    private static void find_if_break(State state, Declaration[] declList) {
      Stack<Branch> stack = new Stack<Branch>();
      Stack<Branch> hanging = new Stack<Branch>();
      Stack<ElseEndBlock> elseStack = new Stack<ElseEndBlock>();
      Branch b = state.begin_branch;
      Stack<Branch> hangingResolver = new Stack<Branch>();
    
      while(b != null) { UnluacAbort.Check();
        while(resolve_if_stack(state, stack, b.line2) != null) {}
      
        while(!elseStack.isEmpty() && elseStack.peek().end <= b.line) { UnluacAbort.Check();
          elseStack.pop();
        }
      
        while(!hangingResolver.isEmpty() && !enclosing_block(state, hangingResolver.peek().line).contains(b.line)) { UnluacAbort.Check();
          resolve_hangers(state, declList, stack, hanging, hangingResolver.pop());
        }
      
        if(is_conditional(b)) {
          Block unprotected = enclosing_unprotected_block(state, b.line);
          if(b.targetFirst > b.targetSecond) throw new InvalidOperationException();
          if(unprotected != null && !unprotected.contains(b.targetSecond)) {
            if(b.targetSecond == unprotected.getUnprotectedTarget()) {
              b.targetSecond = unprotected.getUnprotectedLine();
            }
          }
        
          Block breakable = enclosing_breakable_block(state, b.line);
          if(!stack.isEmpty() && stack.peek().targetSecond < b.targetSecond
            || breakable != null && !breakable.contains(b.targetSecond)
          ) {
            hanging.push(b);
          } else {
            stack.push(b);
          }
        } else if(b.type == Branch.Type.jump) {
          int line = b.line;
        
          Block enclosing = enclosing_block(state, b.line);
        
          int tailTargetSecond = b.targetSecond;
          Block unprotected = enclosing_unprotected_block(state, b.line);
          if(unprotected != null && !unprotected.contains(b.targetSecond)) {
            if(tailTargetSecond == state.resolved[unprotected.getUnprotectedTarget()]) {
              tailTargetSecond = unprotected.getUnprotectedLine();
            }             
          }
        
          bool handled = false;
        
          Block breakable = enclosing_breakable_block(state, line);
          if(breakable != null && (b.targetFirst == breakable.end || b.targetFirst == state.resolved[breakable.end])) {
            Break block = new Break(state.function, b.line, b.targetFirst);
            if(!hanging.isEmpty() && hanging.peek().targetSecond == b.targetFirst
              && enclosing_block(state, hanging.peek().line) == enclosing
              && (stack.isEmpty()
                || stack.peek().line < hanging.peek().line
                || hanging.peek().line > stack.peek().line)
            ) {
              hangingResolver.push(b);
            }
            unredirect_finalsets(state, b.targetFirst, line, breakable.begin);
            state.blocks.Add(block);
            remove_branch(state, b);
            handled = true;
          }
        
          if(!handled && state.function.header.version.usegoto.get() && breakable != null && !breakable.contains(b.targetFirst) && state.resolved[b.targetFirst] != state.resolved[breakable.end]) {
            Goto block = new Goto(state.function, b.line, b.targetFirst);
            if(!hanging.isEmpty() && hanging.peek().targetSecond == b.targetFirst
              && enclosing_block(state, hanging.peek().line) == enclosing
              && (stack.isEmpty() || hanging.peek().line > stack.peek().line)
            ) {
              hangingResolver.push(b);
            }
            unredirect_finalsets(state, b.targetFirst, line, 1);
            state.blocks.Add(block);
            state.labels[b.targetFirst] = true;
            remove_branch(state, b);
            handled = true;
          }
        
          if(!handled && !stack.isEmpty() && stack.peek().targetSecond - 1 == b.line && enclosing.contains(b.line, b.targetSecond) && b.targetSecond > b.line
            && !escapes_outer_if(state, stack, b)) {
            Branch top = stack.peek();
            while(top != null && top.targetSecond - 1 == b.line && splits_decl(top.line, top.targetFirst, top.targetSecond, declList)) { UnluacAbort.Check();
              Block if_block = resolve_if_stack(state, stack, top.targetSecond);
              if(if_block == null) throw new InvalidOperationException();
              top = stack.isEmpty() ? null : stack.peek();
            }
            if(top != null && top.targetSecond - 1 == b.line) {
              if(top.targetSecond != b.targetSecond) {
                // resolve intervening hangers
                while(!hangingResolver.isEmpty() && !hanging.isEmpty() && is_hanger_resolvable(state, declList, hanging.peek(), hangingResolver.peek())) { UnluacAbort.Check();
                  resolve_hanger(state, declList, stack, hanging.pop(), hangingResolver.peek());
                }
              
                resolve_else(state, stack, hanging, elseStack, top, b, tailTargetSecond);
                stack.pop();
              } else if(!splits_decl(top.line, top.targetFirst, top.targetSecond - 1, declList)) {
                // "empty else" case
                b.targetSecond = tailTargetSecond;
                state.blocks.Add(new IfThenElseBlock(
                  state.function, top.cond, top.targetFirst, top.targetSecond, b.targetSecond,
                  get_close_type(state, top.targetSecond - 2), top.targetSecond - 2
                ));
                remove_branch(state, b);
                stack.pop();
              }
            }
            handled = true; // TODO: should this always count as handled?
          }
        
          if(
            !handled
            && breakable != null
            && line + 1 < state.branches.Length && state.branches[line + 1] != null
            && state.branches[line + 1].type == Branch.Type.jump
          ) {
            for(int i = 0; i < hanging.Count; i++) { UnluacAbort.Check();
              Branch hanger = hanging.peek(i);
              if(
                state.resolved[hanger.targetSecond] == state.resolved[breakable.end]
                && line + 1 < state.branches.Length && state.branches[line + 1] != null
                && state.branches[line + 1].targetFirst == hanger.targetSecond
                && !splits_decl(hanger.line, hanger.targetFirst, b.line, declList) // if else
                && !splits_decl(b.line, b.line + 1, b.line + 2, declList) // else break
                && !splits_decl(hanger.line, hanger.targetFirst, b.line + 2, declList) // full
              ) {
                // resolve intervening hangers
                for(int j = i; j > 0; j--) { UnluacAbort.Check();
                  while(!is_hanger_resolvable(state, declList, hanging.peek(), hangingResolver.peek())) { UnluacAbort.Check();
                    hangingResolver.pop();
                  }
                  resolve_hanger(state, declList, stack, hanging.pop(), hangingResolver.peek());
                }
              
                // else break
                Branch top = hanging.pop();
                if(!hangingResolver.isEmpty() && hangingResolver.peek().targetFirst == top.targetSecond) {
                  hangingResolver.pop();
                }
                top.targetSecond = line + 1;
                resolve_else(state, stack, hanging, elseStack, top, b, tailTargetSecond);
                handled = true;
                break;
              } else if(!is_hanger_resolvable(state, declList, hanger, hangingResolver)) {
                break;
              }
            }
          }
        
          if(
            !handled
            && breakable != null && breakable.isSplitable()
            && state.resolved[b.targetFirst] == breakable.getUnprotectedTarget()
            && line + 1 < state.branches.Length && state.branches[line + 1] != null
            && state.branches[line + 1].type == Branch.Type.jump
            && state.resolved[state.branches[line + 1].targetFirst] == state.resolved[breakable.end]
          ) {
            // split while condition (else break)
            Block[] split = breakable.split(b.line, get_close_type(state, b.line - 1));
            foreach(Block block in split) { UnluacAbort.Check();
              state.blocks.Add(block);
            }
            remove_branch(state, b);
            handled = true;
          }
        
          if(
            !handled
            && !stack.isEmpty() && stack.peek().targetSecond == b.targetFirst
            && line + 1 < state.branches.Length && state.branches[line + 1] != null
            && state.branches[line + 1].type == Branch.Type.jump
            && state.branches[line + 1].targetFirst == b.targetFirst
          ) {
            // empty else (redirected)
            Branch top = stack.peek();
            if(!splits_decl(top.line, top.targetFirst, b.line, declList)) {
              top.targetSecond = line + 1;
              b.targetSecond = line + 1;
              state.blocks.Add(new IfThenElseBlock(
                state.function, top.cond, top.targetFirst, top.targetSecond, b.targetSecond,
                get_close_type(state, line - 1), line - 1
              ));
              remove_branch(state, b);
              stack.pop();
            }
            handled = true; // TODO:
          }
        
          if(
            !handled
            && !hanging.isEmpty() && hanging.peek().targetSecond == b.targetFirst
            && line + 1 < state.branches.Length && state.branches[line + 1] != null
            && state.branches[line + 1].type == Branch.Type.jump
            && state.branches[line + 1].targetFirst == b.targetFirst
          ) {
            // empty else (redirected)
            Branch top = hanging.peek();
            if(!splits_decl(top.line, top.targetFirst, b.line, declList)) {
              if(!hangingResolver.isEmpty() && hangingResolver.peek().targetFirst == top.targetSecond) {
                hangingResolver.pop();
              }
              top.targetSecond = line + 1;
              b.targetSecond = line + 1;
              state.blocks.Add(new IfThenElseBlock(
                state.function, top.cond, top.targetFirst, top.targetSecond, b.targetSecond,
                get_close_type(state, line - 1), line - 1
              ));
              remove_branch(state, b);
              hanging.pop();
            }
            handled = true; // TODO:
          }
        
          if(!handled && (state.function.header.version.usegoto.get() || state.r.isNoDebug)) {
            Goto block = new Goto(state.function, b.line, b.targetFirst);
            if(!hanging.isEmpty() && hanging.peek().targetSecond == b.targetFirst && enclosing_block(state, hanging.peek().line) == enclosing) {
              hangingResolver.push(b);
            }
            state.blocks.Add(block);
            state.labels[b.targetFirst] = true;
            remove_branch(state, b);
            handled = true;
          }
        }
        b = b.next;
      }
      while(!hangingResolver.isEmpty()) { UnluacAbort.Check();
        resolve_hangers(state, declList, stack, hanging, hangingResolver.pop());
      }
      while(!hanging.isEmpty()) { UnluacAbort.Check();
        // if break (or if goto)
        Branch top = hanging.pop();
        Block breakable = enclosing_breakable_block(state, top.line);
        if(breakable != null && breakable.end == top.targetSecond) {
          if(state.function.header.version.useifbreakrewrite.get() || state.r.isNoDebug) {
            Block block = new IfThenEndBlock(state.function, state.r, top.cond.inverse(), top.targetFirst - 1, top.targetFirst - 1);
            block.addStatement(new Break(state.function, top.targetFirst - 1, top.targetSecond));
            state.blocks.Add(block);
          } else {
            throw new InvalidOperationException();
          }
        } else if(state.function.header.version.usegoto.get() || state.r.isNoDebug) {
          if(state.function.header.version.useifbreakrewrite.get() || state.r.isNoDebug) {
            Block block = new IfThenEndBlock(state.function, state.r, top.cond.inverse(), top.targetFirst - 1, top.targetFirst - 1);
            block.addStatement(new Goto(state.function, top.targetFirst - 1, top.targetSecond));
            state.blocks.Add(block);
            state.labels[top.targetSecond] = true;
          } else {
            // No version supports goto without if break rewrite
            throw new InvalidOperationException();
          }
        } else {
          throw new InvalidOperationException();
        }
        remove_branch(state, top);
      }
      while(resolve_if_stack(state, stack, int.MaxValue) != null) {}
    }
  
    private static void unredirect_finalsets(State state, int target, int line, int begin) {
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(b.type == Branch.Type.finalset) {
          if(b.targetSecond == target && b.line < line && b.line >= begin) {
            b.targetFirst = line - 1;
            b.targetSecond = line;
            if(b.finalset != null) {
              b.finalset.line = line - 1;
            }
          }
        }
        b = b.next;
      }
    }
  
    private static void find_set_blocks(State state) {
      List<Block> blocks = state.blocks;
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(is_assignment(b) || b.type == Branch.Type.finalset) {
          if(b.finalset != null) {
            FinalSetCondition c = b.finalset;
            Op op = state.code.op(c.line);
            if(c.line >= 2 && (op == Op.MMBIN || op == Op.MMBINI || op == Op.MMBINK || op == Op.EXTRAARG)) {
              c.line--;
              if(b.targetFirst == c.line + 1) {
                b.targetFirst = c.line;
              }
            }
            while(state.code.isUpvalueDeclaration(c.line)) { UnluacAbort.Check();
              c.line--;
              if(b.targetFirst == c.line + 1) {
                b.targetFirst = c.line;
              }
            }
          
            if(is_jmp_raw(state, c.line)) {
              c.type = FinalSetCondition.Type.REGISTER;
            } else {
              c.type = FinalSetCondition.Type.VALUE;
            }
          }
          if(b.cond == b.finalset) {
            remove_branch(state, b);
          } else {
            Block block = new SetBlock(state.function, b.cond, b.target, b.line, b.targetFirst, b.targetSecond, state.r);
            blocks.Add(block);
            remove_branch(state, b);
          }
        }
        b = b.next;
      }
    }
  
    private static Block enclosing_block(State state, int line) {
      Block enclosing = null;
      foreach(Block block in state.blocks) { UnluacAbort.Check();
        if(block.contains(line)) {
          if(enclosing == null || enclosing.contains(block)) {
            enclosing = block;
          }
        }
      }
      return enclosing;
    }
  
    private static Block enclosing_breakable_block(State state, int line) {
      Block enclosing = null;
      foreach(Block block in state.blocks) { UnluacAbort.Check();
        if(block.contains(line) && block.breakable()) {
          if(enclosing == null || enclosing.contains(block)) {
            enclosing = block;
          }
        }
      }
      return enclosing;
    }
  
    private static Block enclosing_unprotected_block(State state, int line) {
      Block enclosing = null;
      foreach(Block block in state.blocks) { UnluacAbort.Check();
        if(block.contains(line) && block.isUnprotected()) {
          if(enclosing == null || enclosing.contains(block)) {
            enclosing = block;
          }
        }
      }
      return enclosing;
    }
  
    private static void find_pseudo_goto_statements(State state, Declaration[] declList) {
      Branch b = state.begin_branch;
      while(b != null) { UnluacAbort.Check();
        if(b.type == Branch.Type.jump && b.targetFirst > b.line) {
          int end = b.targetFirst;
          Block smallestEnclosing = null;
          foreach(Block block in state.blocks) { UnluacAbort.Check();
            if(block.contains(b.line) && block.contains(end - 1)) {
              if(smallestEnclosing == null || smallestEnclosing.contains(block)) {
                smallestEnclosing = block;
              }
            }
          }
          if(smallestEnclosing != null) {
            // Should always find the outer block at least...
            Block wrapping = null;
            foreach(Block block in state.blocks) { UnluacAbort.Check();
              if(block != smallestEnclosing && smallestEnclosing.contains(block) && block.contains(b.line)) {
                if(wrapping == null || block.contains(wrapping)) {
                  wrapping = block;
                }
              }
            }
            int begin = smallestEnclosing.begin;
            if(wrapping != null) {
              begin = Math.Max(wrapping.begin - 1, smallestEnclosing.begin);
              //beginMax = begin;
            }
            int lowerBound = int.MinValue;
            int upperBound = int.MaxValue;
            int scopeAdjust = -1;
            foreach(Declaration decl in declList) { UnluacAbort.Check();
              //if(decl.begin >= begin && decl.begin < end) {
              
              //}
              if(decl.end >= begin && decl.end <= end + scopeAdjust) {
                if(decl.begin < begin) {
                  upperBound = Math.Min(decl.begin, upperBound);
                }
              }
              if(decl.begin >= begin && decl.begin <= end + scopeAdjust && decl.end > end + scopeAdjust) {
                lowerBound = Math.Max(decl.begin + 1, lowerBound);
                begin = decl.begin + 1;
              }
            }
            if(lowerBound > upperBound) {
              throw new InvalidOperationException();
            }
            begin = Math.Max(lowerBound, begin);
            begin = Math.Min(upperBound, begin);
            Block breakable = enclosing_breakable_block(state, b.line);
            if(breakable != null) {
              begin = Math.Max(breakable.begin, begin);
            }
            bool containsBreak = false;
            OnceLoop loop = new OnceLoop(state.function, begin, end);
            foreach(Block block in state.blocks) { UnluacAbort.Check();
              if(loop.contains(block) && block is Break) {
                containsBreak = true;
                break;
              }
            }
            if(containsBreak) {
              // TODO: close type
              state.blocks.Add(new IfThenElseBlock(state.function, FixedCondition.TRUE, begin, b.line + 1, end, CloseType.NONE, -1));
              state.blocks.Add(new ElseEndBlock(state.function, b.line + 1, end, CloseType.NONE, -1));
              remove_branch(state, b);
            } else {
              state.blocks.Add(loop);
              Branch b2 = b;
              while(b2 != null) { UnluacAbort.Check();
                if(b2.type == Branch.Type.jump && b2.targetFirst > b2.line && b2.targetFirst == b.targetFirst) {
                  Break breakStatement = new Break(state.function, b2.line, b2.targetFirst);
                  state.blocks.Add(breakStatement);
                  breakStatement.comment = "pseudo-goto";
                  remove_branch(state, b2);
                  if(b.next == b2) {
                    b = b2;
                  }
                }
                b2 = b2.next;
              }
            }
          }
        }
        b = b.next;
      }
    }
  
    private static void find_do_blocks(State state, Declaration[] declList) {
      List<Block> newBlocks = new List<Block>();
      foreach(Block block in state.blocks) { UnluacAbort.Check();
        if(block.hasCloseLine() && block.getCloseLine() >= 1) {
          int closeLine = block.getCloseLine();
          Block enclosing = enclosing_block(state, closeLine);
          if((enclosing == block || enclosing.contains(block)) && is_close(state, closeLine)) {
            int register = get_close_value(state, closeLine);
            bool close = true;
            Declaration closeDecl = null;
            foreach(Declaration decl in declList) { UnluacAbort.Check();
              if(!decl.forLoop && !decl.forLoopExplicit && block.contains(decl.begin)) {
                if(decl.register < register) {
                  close = false;
                } else if(decl.register == register) {
                  closeDecl = decl;
                }
              }
            }
            if(close) {
              block.useClose();
            } else if(closeDecl != null) {
              Block inner = new DoEndBlock(state.function, closeDecl.begin, closeDecl.end + 1);
              inner.closeRegister = register;
              newBlocks.Add(inner);
              strictScopeCheck(state);
            }
          }
        }
      }
      state.blocks.addAll(newBlocks);
    
      foreach(Declaration decl in declList) { UnluacAbort.Check();
        int begin = decl.begin;
        if(!decl.forLoop && !decl.forLoopExplicit) {
          bool needsDoEnd = true;
          foreach(Block block in state.blocks) { UnluacAbort.Check();
            if(block.contains(decl.begin)) {
              if(block.scopeEnd() == decl.end) {
                block.useScope();
                needsDoEnd = false;
                break;
              } else if(block.scopeEnd() < decl.end) {
                begin = Math.Min(begin, block.begin);
              }
            }
          }
          if(needsDoEnd) {
            // Without accounting for the order of declarations, we might
            // create another do..end block later that would eliminate the
            // need for this one. But order of decls should fix this.
            state.blocks.Add(new DoEndBlock(state.function, begin, decl.end + 1));
            strictScopeCheck(state);
          }
        }
      }
    }
  
    private static void strictScopeCheck(State state) {
      if(state.function.header.config.strict_scope) {
        throw new Exception("Violation of strict scope rule");
      }
    }
  
    private static bool is_conditional(Branch b) {
      return b.type == Branch.Type.comparison || b.type == Branch.Type.test;
    }
  
    private static bool is_assignment(Branch b) {
      return b.type == Branch.Type.testset;
    }
  
    private static bool is_assignment(Branch b, int r) {
      return b.type == Branch.Type.testset || b.type == Branch.Type.test && b.target == r;
    }
  
    private static bool adjacent(State state, Branch branch0, Branch branch1) {
      if(branch1.finalset != null && branch0.finalset == branch1.finalset) {
        // With redirects, there can be real statements between a finalset and paired branches.
        return true;
      } else if(branch0 == null || branch1 == null) {
        return false;
      } else {
        bool adjacent = branch0.targetFirst <= branch1.line;
        if(adjacent) {
          adjacent = !has_statement(state, branch0.targetFirst, branch1.line - 1);
          adjacent = adjacent && !state.reverse_targets[branch1.line];
        }
        return adjacent;
      }
    }
  
    private static Branch combine_left(State state, Branch branch1) {
      if(is_conditional(branch1)) {
        return combine_conditional(state, branch1);
      } else if(is_assignment(branch1) || branch1.type == Branch.Type.finalset) {
        return combine_assignment(state, branch1);
      } else {
        return branch1;
      }
    }
  
    private static readonly bool noEmptyIfStop = Environment.GetEnvironmentVariable("UNLUAC_NO_EMPTYIF") == "1";

    private static Branch combine_conditional(State state, Branch branch1) {
      Branch branch0 = branch1.previous;
      Branch branchn = branch1;
      while(branch0 != null && branch0.line > branch1.line) { UnluacAbort.Check();
        branch0 = branch0.previous;
      }
      while(branch0 != null && branchn == branch1 && adjacent(state, branch0, branch1)) { UnluacAbort.Check();
        branchn = combine_conditional_helper(state, branch0, branch1);
        if(branch0.targetSecond > branch1.targetFirst) break;
        // Nautilus: an empty if (both its exits land on the same line) is a statement of its own; a test before it
        // cannot join one after it (if a then if dbg then end if b then ... end end is not "if a and b")
        if(branchn == branch1 && branch0.targetFirst == branch0.targetSecond && is_conditional(branch0) && !noEmptyIfStop) break;
        branch0 = branch0.previous;
      }
      return branchn;
    }
  
    private static Branch combine_conditional_helper(State state, Branch branch0, Branch branch1) {
      if(is_conditional(branch0) && is_conditional(branch1)) {
        int branch0TargetSecond = branch0.targetSecond;
        if(is_jmp(state, branch1.targetFirst) && state.code.target(branch1.targetFirst) == branch0TargetSecond) {
          // Handle redirected target
          branch0TargetSecond = branch1.targetFirst;
        }
        if(branch0TargetSecond == branch1.targetFirst) {
          // Combination if not branch0 or branch1 then
          branch0 = combine_conditional(state, branch0);
          Condition c = new OrCondition(branch0.cond.inverse(), branch1.cond);
          Branch branchn = new Branch(branch0.line, branch1.line2, Branch.Type.comparison, c, branch1.targetFirst, branch1.targetSecond, branch1.finalset);
          branchn.inverseValue = branch1.inverseValue;
          if(verbose) Console.Error.WriteLine("conditional or " + branchn.line);
          replace_branch(state, branch0, branch1, branchn);
          return combine_conditional(state, branchn);
        } else if(branch0TargetSecond == branch1.targetSecond) {
          // Combination if branch0 and branch1 then
          branch0 = combine_conditional(state, branch0);
          Condition c = new AndCondition(branch0.cond, branch1.cond);
          Branch branchn = new Branch(branch0.line, branch1.line2, Branch.Type.comparison, c, branch1.targetFirst, branch1.targetSecond, branch1.finalset);
          branchn.inverseValue = branch1.inverseValue;
          if(verbose) Console.Error.WriteLine("conditional and " + branchn.line);
          replace_branch(state, branch0, branch1, branchn);
          return combine_conditional(state, branchn);
        }
      }
      return branch1;
    }
  
    private static Branch combine_assignment(State state, Branch branch1) {
      Branch branch0 = branch1.previous;
      Branch branchn = branch1;
      while(branch0 != null && branchn == branch1) { UnluacAbort.Check();
        branchn = combine_assignment_helper(state, branch0, branch1);
        if(branch1.cond == branch1.finalset) {
          // keep searching for the first branch paired with a raw finalset
        } else if(branch0.cond == branch0.finalset) {
          // ignore duped finalset
        } else if(branch0.targetSecond > branch1.targetFirst) {
          break;
        }
        branch0 = branch0.previous;
      }
      return branchn;
    }
  
    private static Branch combine_assignment_helper(State state, Branch branch0, Branch branch1) {
      if(adjacent(state, branch0, branch1)) {
        int register = branch1.target;
        if(branch1.target == -1) {
          throw new InvalidOperationException();
        }
        //Console.Error.WriteLine("blah " + branch1.line + " " + branch0.line);
        if(is_conditional(branch0) && is_assignment(branch1)) {
          //Console.Error.WriteLine("bridge cand " + branch1.line + " " + branch0.line);
          if(branch0.targetSecond == branch1.targetFirst) {
            bool inverse = branch0.inverseValue;
            if(verbose) Console.Error.WriteLine("bridge " + (inverse ? "or" : "and") + " " + branch1.line + " " + branch0.line);
            branch0 = combine_conditional(state, branch0);
            if(inverse != branch0.inverseValue) throw new InvalidOperationException();
            Condition c;
            if(!branch1.inverseValue) {
              //Console.Error.WriteLine("bridge or " + branch0.line + " " + branch0.inverseValue);
              c = new OrCondition(branch0.cond.inverse(), branch1.cond); 
            } else {
              //Console.Error.WriteLine("bridge and " + branch0.line + " " + branch0.inverseValue);
              c = new AndCondition(branch0.cond, branch1.cond);
            }
            Branch branchn = new Branch(branch0.line, branch1.line2, branch1.type, c, branch1.targetFirst, branch1.targetSecond, branch1.finalset);
            branchn.inverseValue = branch1.inverseValue;
            branchn.target = register;
            replace_branch(state, branch0, branch1, branchn);
            return combine_assignment(state, branchn);
          } else if(branch0.targetSecond == branch1.targetSecond) {
            /*
            Condition c = new AndCondition(branch0.cond, branch1.cond);
            Branch branchn = new Branch(branch0.line, Branch.Type.comparison, c, branch1.targetFirst, branch1.targetSecond);
            replace_branch(state, branch0, branch1, branchn);
            return branchn;
            */
          }
        }
      
        if(is_assignment(branch0, register) && is_assignment(branch1) && branch0.inverseValue == branch1.inverseValue) {
          if(branch0.targetSecond == branch1.targetSecond) {
            Condition c;
            //Console.Error.WriteLine("preassign " + branch1.line + " " + branch0.line + " " + branch0.targetSecond);
            if(verbose) Console.Error.WriteLine("assign " + (branch0.inverseValue ? "or" : "and") + " " + branch1.line + " " + branch0.line);
            if(is_conditional(branch0)) {
              branch0 = combine_conditional(state, branch0);
              if(branch0.inverseValue) {
                branch0.cond = branch0.cond.inverse(); // inverse has been double handled; undo it
              }
            } else {
              bool inverse = branch0.inverseValue;
              branch0 = combine_assignment(state, branch0);
              if(inverse != branch0.inverseValue) throw new InvalidOperationException();
            }
            if(branch0.inverseValue) {
              //Console.Error.WriteLine("assign and " + branch1.line + " " + branch0.line);
              c = new OrCondition(branch0.cond, branch1.cond);
            } else {
              //Console.Error.WriteLine("assign or " + branch1.line + " " + branch0.line);
              c = new AndCondition(branch0.cond, branch1.cond);
            }
            Branch branchn = new Branch(branch0.line, branch1.line2, branch1.type, c, branch1.targetFirst, branch1.targetSecond, branch1.finalset);
            branchn.inverseValue = branch1.inverseValue;
            branchn.target = register;
            replace_branch(state, branch0, branch1, branchn);
            return combine_assignment(state, branchn);
          }
        }
        if(is_assignment(branch0, register) && branch1.type == Branch.Type.finalset) {
          if(branch0.targetSecond == branch1.targetSecond) {
            Condition c;
            //Console.Error.WriteLine("preassign " + branch1.line + " " + branch0.line);
            if(branch0.finalset != null && branch0.finalset != branch1.finalset) {
              Branch b = branch0.next;
              while(b != null) { UnluacAbort.Check();
                if(b.cond == branch0.finalset) {
                  remove_branch(state, b);
                  break;
                }
                b = b.next;
              }
            }
          
            if(is_conditional(branch0)) {
              branch0 = combine_conditional(state, branch0);
              if(branch0.inverseValue) {
                branch0.cond = branch0.cond.inverse(); // inverse has been double handled; undo it
              }
            } else {
              bool inverse = branch0.inverseValue;
              branch0 = combine_assignment(state, branch0);
              if(inverse != branch0.inverseValue) throw new InvalidOperationException();
            }
            if(verbose) Console.Error.WriteLine("assign " + (branch0.inverseValue ? "or" : "and") + " " + branch1.line + " " + branch0.line);
          
            if(branch0.inverseValue) {
              //Console.Error.WriteLine("assign or " + branch1.line + " " + branch0.line);
              c = new OrCondition(branch0.cond, branch1.cond);
            } else {
              //Console.Error.WriteLine("assign and " + branch1.line + " " + branch0.line);
              c = new AndCondition(branch0.cond, branch1.cond);
            }
            Branch branchn = new Branch(branch0.line, branch1.line2, Branch.Type.finalset, c, branch1.targetFirst, branch1.targetSecond, branch1.finalset);
            branchn.target = register;
            replace_branch(state, branch0, branch1, branchn);
            return combine_assignment(state, branchn);
          }
        }
      }
      return branch1;
    }
  
    private static void raw_add_branch(State state, Branch b) {
      if(b.type == Branch.Type.finalset) {
        List<Branch> list = state.finalsetbranches[b.line];
        if(list == null) {
          list = new List<Branch>();
          state.finalsetbranches[b.line] = list;
        }
        list.Add(b);
      } else if(b.type == Branch.Type.testset) {
        state.setbranches[b.line] = b;
      } else {
        state.branches[b.line] = b;
      }
    }
  
    private static void raw_remove_branch(State state, Branch b) {
      if(b.type == Branch.Type.finalset) {
        List<Branch> list = state.finalsetbranches[b.line];
        if(list == null) {
          throw new InvalidOperationException();
        }
        list.removeObject(b);
      } else if(b.type == Branch.Type.testset) {
        state.setbranches[b.line] = null;
      } else {
        state.branches[b.line] = null;
      }
    }
  
    private static void replace_branch(State state, Branch branch0, Branch branch1, Branch branchn) {
      remove_branch(state, branch0);
      raw_remove_branch(state, branch1);
      branchn.previous = branch1.previous;
      if(branchn.previous == null) {
        state.begin_branch = branchn;
      } else {
        branchn.previous.next = branchn;
      }
      branchn.next = branch1.next;
      if(branchn.next == null) {
        state.end_branch = branchn;
      } else {
        branchn.next.previous = branchn;
      }
      raw_add_branch(state, branchn);
    }
  
    private static void remove_branch(State state, Branch b) {
      raw_remove_branch(state, b);
      Branch prev = b.previous;
      Branch next = b.next;
      if(prev != null) {
        prev.next = next;
      } else {
        state.begin_branch = next;
      }
      if(next != null) {
        next.previous = prev;
      } else {
        state.end_branch = prev;
      }
    }
  
    private static void insert_branch(State state, Branch b) {
      raw_add_branch(state, b);
    }
  
    private static void link_branches(State state) {
      Branch previous = null;
      for(int index = 0; index < state.branches.Length; index++) { UnluacAbort.Check();
        for(int array = 0; array < 3; array ++) { UnluacAbort.Check();
          if(array == 0) {
            List<Branch> list = state.finalsetbranches[index];
            if(list != null) {
              foreach(Branch b in list) { UnluacAbort.Check();
                b.previous = previous;
                if(previous != null) {
                  previous.next = b;
                } else {
                  state.begin_branch = b;
                }
                previous = b;
              }
            }
          } else {
            Branch[] branches;
            if(array == 1) {
              branches = state.setbranches;
            } else {
              branches = state.branches;
            }
            Branch b = branches[index];
            if(b != null) {
              b.previous = previous;
              if(previous != null) {
                previous.next = b;
              } else {
                state.begin_branch = b;
              }
              previous = b;
            }
          }
        }
      }
      state.end_branch = previous;
    }
  
    private static bool is_jmp_raw(State state, int line) {
      Op op = state.code.op(line);
      return op == Op.JMP || op == Op.JMP52 || op == Op.JMP54;
    }
  
    private static bool is_jmp(State state, int line) {
      Code code = state.code;
      Op op = code.op(line);
      if(op == Op.JMP || op == Op.JMP54) {
        return true;
      } else if(op == Op.JMP52) {
        return !is_close(state, line);
      } else {
        return false;
      }
    }
  
    private static bool is_close(State state, int line) {
      Code code = state.code;
      Op op = code.op(line);
      if(op == Op.CLOSE) {
        return true;
      } else if(op == Op.JMP52) {
        int target = code.target(line);
        if(target == line + 1) {
          return code.A(line) != 0;
        } else {
          if(line + 1 <= code.Length && code.op(line + 1) == Op.JMP52) {
            return target == code.target(line + 1) && code.A(line) != 0;
          } else {
            return false;
          }
        }
      } else {
        return false;
      }
    }
  
    private static int get_close_value(State state, int line) {
      Code code = state.code;
      Op op = code.op(line);
      if(op == Op.CLOSE) {
        return code.A(line);
      } else if(op == Op.JMP52) {
        return code.A(line) - 1;
      } else {
        throw new InvalidOperationException();
      }
    }
  
    private static CloseType get_close_type(State state, int line) {
      if(line < 1 || !is_close(state, line)) {
        return CloseType.NONE;
      } else {
        Op op = state.code.op(line);
        if(op == Op.CLOSE) {
          return state.function.header.version.closesemantics.get() == Version.CloseSemantics.LUA54 ? CloseType.CLOSE54 : CloseType.CLOSE;
        } else {
          return CloseType.JMP;
        }
      }
    }
  
    private static bool has_statement(State state, int begin, int end) {
      for(int line = begin; line <= end; line++) { UnluacAbort.Check();
        if(is_statement(state, line)) {
          return true;
        }
      }
      return state.d.hasStatement(begin, end);
    }
  
    private static bool is_statement(State state, int line) {
      if(state.reverse_targets[line]) return true;
      Registers r = state.r;
      if(!r.getNewLocals(line).isEmpty()) return true;
      Code code = state.code;
      if(code.isUpvalueDeclaration(line)) return false;
      switch(code.op(line).id) {
        case OpId.MOVE:
        case OpId.LOADI: case OpId.LOADF: case OpId.LOADK: case OpId.LOADKX:
        case OpId.LOADBOOL: case OpId.LOADFALSE: case OpId.LOADTRUE: case OpId.LFALSESKIP:
        case OpId.GETGLOBAL:
        case OpId.GETUPVAL:
        case OpId.GETTABUP: case OpId.GETTABUP54:
        case OpId.GETTABLE: case OpId.GETTABLE54: case OpId.GETI: case OpId.GETFIELD:
        case OpId.NEWTABLE50: case OpId.NEWTABLE: case OpId.NEWTABLE54:
        case OpId.ADD: case OpId.SUB: case OpId.MUL: case OpId.DIV: case OpId.IDIV: case OpId.MOD: case OpId.POW: case OpId.BAND: case OpId.BOR: case OpId.BXOR: case OpId.SHL: case OpId.SHR:
        case OpId.UNM: case OpId.NOT: case OpId.LEN: case OpId.BNOT:
        case OpId.CONCAT: case OpId.CONCAT54:
        case OpId.CLOSURE:
        case OpId.TESTSET: case OpId.TESTSET54:
          return r.isLocal(code.A(line), line);
        case OpId.ADD54: case OpId.SUB54: case OpId.MUL54: case OpId.DIV54: case OpId.IDIV54: case OpId.MOD54: case OpId.POW54: case OpId.BAND54: case OpId.BOR54: case OpId.BXOR54: case OpId.SHL54: case OpId.SHR54:
        case OpId.ADDK: case OpId.SUBK: case OpId.MULK: case OpId.DIVK: case OpId.IDIVK: case OpId.MODK: case OpId.POWK: case OpId.BANDK: case OpId.BORK: case OpId.BXORK:
        case OpId.ADDI: case OpId.SHLI: case OpId.SHRI:
          return false; // only count following MMBIN* instruction
        case OpId.MMBIN: case OpId.MMBINI: case OpId.MMBINK:
          if(line <= 1) throw new InvalidOperationException();
          return r.isLocal(code.A(line - 1), line - 1);
       case OpId.LOADNIL:
          for(int register = code.A(line); register <= code.B(line); register++) { UnluacAbort.Check();
            if(r.isLocal(register, line)) {
              return true;
            }
          }
          return false;
        case OpId.LOADNIL52:
          for(int register = code.A(line); register <= code.A(line) + code.B(line); register++) { UnluacAbort.Check();
            if(r.isLocal(register, line)) {
              return true;
            }
          }
          return false;
        case OpId.SETGLOBAL:
        case OpId.SETUPVAL:
        case OpId.SETTABUP: case OpId.SETTABUP54:
        case OpId.TAILCALL: case OpId.TAILCALL54:
        case OpId.RETURN: case OpId.RETURN54: case OpId.RETURN0: case OpId.RETURN1:
        case OpId.FORLOOP: case OpId.FORLOOP54:
        case OpId.FORPREP: case OpId.FORPREP54:
        case OpId.TFORCALL: case OpId.TFORCALL54:
        case OpId.TFORLOOP: case OpId.TFORLOOP52: case OpId.TFORLOOP54:
        case OpId.TFORPREP: case OpId.TFORPREP54:
        case OpId.CLOSE:
        case OpId.TBC: // TODO: ?
          return true;
        case OpId.TEST50:
          return code.A(line) != code.B(line) && r.isLocal(code.A(line), line);
        case OpId.SELF: case OpId.SELF54:
          return r.isLocal(code.A(line), line) || r.isLocal(code.A(line) + 1, line);
        case OpId.EQ: case OpId.LT: case OpId.LE:
        case OpId.EQ54: case OpId.LT54: case OpId.LE54:
        case OpId.EQK: case OpId.EQI: case OpId.LTI: case OpId.LEI: case OpId.GTI: case OpId.GEI:
        case OpId.TEST: case OpId.TEST54:
        case OpId.SETLIST50: case OpId.SETLISTO: case OpId.SETLIST: case OpId.SETLIST52: case OpId.SETLIST54:
        case OpId.VARARGPREP:
        case OpId.EXTRAARG:
        case OpId.EXTRABYTE:
          return false;
        case OpId.JMP:
        case OpId.JMP52: // TODO: CLOSE?
        case OpId.JMP54:
          if(line == 1) {
            return true;
          } else {
            Op prev = line >= 2 ? code.op(line - 1) : null;
            Op next = line + 1 <= code.Length ? code.op(line + 1) : null;
            if(prev == Op.EQ) return false;
            if(prev == Op.LT) return false;
            if(prev == Op.LE) return false;
            if(prev == Op.EQ54) return false;
            if(prev == Op.LT54) return false;
            if(prev == Op.LE54) return false;
            if(prev == Op.EQK) return false;
            if(prev == Op.EQI) return false;
            if(prev == Op.LTI) return false;
            if(prev == Op.LEI) return false;
            if(prev == Op.GTI) return false;
            if(prev == Op.GEI) return false;
            if(prev == Op.TEST50) return false;
            if(prev == Op.TEST) return false;
            if(prev == Op.TEST54) return false;
            if(prev == Op.TESTSET) return false;
            if(prev == Op.TESTSET54) return false;
            if(next == Op.LOADBOOL && code.C(line + 1) != 0) return false;
            if(next == Op.LFALSESKIP) return false;
            return true;
          }
        case OpId.CALL: {
          int a = code.A(line);
          int c = code.C(line);
          if(c == 1) {
            return true;
          }
          if(c == 0) c = r.registers - a + 1;
          for(int register = a; register < a + c - 1; register++) { UnluacAbort.Check();
            if(r.isLocal(register, line)) {
              return true;
            }
          }
          return false;
        }
        case OpId.VARARG: {
          int a = code.A(line);
          int b = code.B(line);
          if(b == 0) b = r.registers - a + 1;
          for(int register = a; register < a + b - 1; register++) { UnluacAbort.Check();
            if(r.isLocal(register, line)) {
              return true;
            }
          }
          return false;
        }
        case OpId.VARARG54: {
          int a = code.A(line);
          int c = code.C(line);
          if(c == 0) c = r.registers - a + 1;
          for(int register = a; register < a + c - 1; register++) { UnluacAbort.Check();
            if(r.isLocal(register, line)) {
              return true;
            }
          }
          return false;
        }
        case OpId.SETTABLE: case OpId.SETTABLE54:
        case OpId.SETI: case OpId.SETFIELD:
          // special case -- this is actually ambiguous and must be resolved by the decompiler check
          return false;
        case OpId.DEFAULT: case OpId.DEFAULT54:
          throw new InvalidOperationException();
      }
      throw new InvalidOperationException("Illegal opcode: " + code.op(line));
    }
  
    // static only
    private ControlFlowHandler() {
    }
  
  }
}
