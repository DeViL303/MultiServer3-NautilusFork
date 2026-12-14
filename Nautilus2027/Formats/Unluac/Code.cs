// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class Code {
  
    private readonly CodeExtract extractor;
    private readonly OpcodeMap map;
    private readonly int[] code;
    private readonly bool[] extraByte;
    private readonly bool[] upvalue;
    public readonly int length;

    /// <summary>Java has both the field `length` and the method `length()`; both are the instruction count.</summary>
    public int Length => length;
  
    public Code(LFunction function) {
      this.code = function.code;
      this.length = code.Length;
      map = function.header.opmap;
      extractor = function.header.extractor;
      extraByte = new bool[length];
      for(int i = 0; i < length; i++) {
        int line = i + 1;
        Op o = op(line);
        extraByte[i] = o != null && o.hasExtraByte(codepoint(line), extractor);
      }
      upvalue = new bool[length];
      if(function.header.version.upvaluedeclarationtype.get() == Version.UpvalueDeclarationType.INLINE) {
        for(int i = 0; i < length; i++) {
          int line = i + 1;
          if(op(line) == Op.CLOSURE) {
            int f = Bx(line);
            if(f < function.functions.Length) {
              int nups = function.functions[f].numUpvalues;
              for(int j = 1; j <= nups; j++) {
                if(i + j < length) {
                  upvalue[i + j] = true;
                }
              }
            }
          }
        }
      }
    }
  
    public CodeExtract getExtractor() {
      return extractor;
    }
  
    //public bool reentered = false;
  
    /**
     * Returns the operation indicated by the instruction at the given line.
     */
    public Op op(int line) {
      /*if(!reentered) {
        reentered = true;
        System.out.println("line " + line + ": " + toString(line));
        reentered = false;
      }*/
      if(line >= 2 && extraByte[line - 2]) {
        return Op.EXTRABYTE;
      } else {
        return map.get(opcode(line));
      }
    }
  
    public int opcode(int line) {
      return extractor.op.extract(code[line - 1]);
    }
  
    /**
     * Returns the A field of the instruction at the given line.
     */
    public int A(int line) {
      return extractor.A.extract(code[line - 1]);
    }
  
    /**
     * Returns the C field of the instruction at the given line.
     */
    public int C(int line) {
      return extractor.C.extract(code[line - 1]);
    }
  
    /**
     * Returns the sC (signed C) field of the instruction at the given line.
     */
    public int sC(int line) {
      int c = C(line);
      return c - extractor.C.max() / 2;
    }
  
  
    /**
     * Returns the k field of the instruction at the given line (1 is true, 0 is false).
     */
    public bool k(int line) {
      return extractor.k.extract(code[line - 1]) != 0;
    }
  
    /**
     * Returns the B field of the instruction at the given line.
     */
    public int B(int line) {
      return extractor.B.extract(code[line - 1]);
    }
  
    /**
     * Returns the sB (signed B) field of the instruction at the given line.
     */
    public int sB(int line) {
      int b = B(line);
      return b - extractor.B.max() / 2;
    }
  
    /**
     * Returns the Ax field (A extended) of the instruction at the given line.
     */
    public int Ax(int line) {
      return extractor.Ax.extract(code[line - 1]);
    }
  
    /**
     * Returns the Bx field (B extended) of the instruction at the given line.
     */
    public int Bx(int line) {
      return extractor.Bx.extract(code[line - 1]);
    }
  
    /**
     * Returns the sBx field (signed B extended) of the instruction at the given line.
     */
    public int sBx(int line) {
      return extractor.sBx.extract(code[line - 1]);
    }
  
    /**
     * Returns the absolute target address of a jump instruction and the given line.
     * This field will be chosen automatically based on the opcode.
     */
    public int target(int line) {
      return line + 1 + op(line).jumpField(codepoint(line), extractor);
    }
  
    public int register(int line) {
      return op(line).target(codepoint(line), extractor);
    }
  
    /**
     * Returns the full instruction codepoint at the given line.
     */
    public int codepoint(int line) {
      return code[line - 1];
    }
  
    public bool isUpvalueDeclaration(int line) {
      return upvalue[line - 1];
    }
  

  
    public string toString(int line) {
      return op(line).codePointToString(0, null, codepoint(line), extractor, null, false);
    }
  
  }
}
