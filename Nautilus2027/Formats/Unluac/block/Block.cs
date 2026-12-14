// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public abstract class Block : Statement, IComparable<Block> {

    protected LFunction function;
    public int begin;
    public int end;
    public int closeRegister;
    private int priority;
    public bool loopRedirectAdjustment = false;
    protected bool scopeUsed = false;
  
    public Block(LFunction function, int begin, int end, int priority) {
      this.function = function;
      this.begin = begin;
      this.end = end;
      this.closeRegister = -1;
      this.priority = priority;
    }
  
    abstract public void addStatement(Statement statement);
  
    public virtual void resolve(Registers r) {}
  
    public virtual bool contains(Block block) {
      return contains(block.begin, block.end);
    }
  
    public virtual bool contains(int line) {
      return begin <= line && line < end;
    }
  
    public virtual bool contains(int begin, int end) {
      return this.begin <= begin && this.end >= end;
    }
  
    public virtual int scopeEnd() {
      return end - 1;
    }
  
    public virtual void useScope() {
      scopeUsed = true;
    }
  
    public virtual bool hasCloseLine() {
      return false;
    }
  
    public virtual int getCloseLine() {
      throw new InvalidOperationException();
    }
  
    public virtual void useClose() {
      throw new InvalidOperationException();
    }
  
    abstract public bool hasHeader();
  
    /**
     * An unprotected block is one that ends in a JMP instruction.
     * If this is the case, any inner statement that tries to jump
     * to the end of this block will be redirected.
     * 
     * (One of the Lua compiler's few optimizations is that is changes
     * any JMP that targets another JMP to the ultimate target. This
     * is what I call redirection.)
     */
    abstract public bool isUnprotected();
  
    public virtual int getUnprotectedTarget() {
      throw new InvalidOperationException(this.ToString());
    }
  
    public virtual int getUnprotectedLine() {
      throw new InvalidOperationException(this.ToString());
    }
  
    abstract public int getLoopback();
  
    abstract public bool breakable();
  
    abstract public bool isContainer();
  
    abstract public bool isEmpty();
  
    public virtual bool allowsPreDeclare() {
      return false;
    }
  
    public virtual bool isSplitable() {
      return false;
    }
  
    public virtual Block[] split(int line, CloseType closeType) {
      throw new InvalidOperationException();
    }
  
    public int CompareTo(Block other) => compareTo(other);

    public virtual int compareTo(Block block) {
      if(this.begin < block.begin) {
        return -1;
      } else if(this.begin == block.begin) {
        if(this.end < block.end) {
          return 1;
        } else if(this.end == block.end) {
          return this.priority - block.priority;
        } else {
          return -1;
        }
      } else {
        return 1;
      }
    }  
  
    public virtual Operation process(Decompiler d) {
      Statement statement = this;
      return new LambdaOperation(end - 1, (r, block) => new List<Statement> { statement });
    }
  
  }
}
