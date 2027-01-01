// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;

namespace Nautilus2027.Unluac
{
  public class Constant {

    private enum Type {
      NIL,
      BOOLEAN,
      NUMBER,
      STRING,
    }
  
    private readonly Type type;
  
    private readonly bool _bool;
    private readonly LNumber number;
    private readonly string _string;
  
    public Constant(int constant) {
      type = Type.NUMBER;
      _bool = false;
      number = LNumber.makeInteger(constant);
      _string = null;
    }
  
    public Constant(double x) {
      type = Type.NUMBER;
      _bool = false;
      number = LNumber.makeDouble(x);
      _string = null;
    }
  
    public Constant(LObject constant) {
      if(constant is LNil) {
        type = Type.NIL;
        _bool = false;
        number = null;
        _string = null;
      } else if(constant is LBoolean) {
        type = Type.BOOLEAN;
        _bool = constant == LBoolean.LTRUE;
        number = null;
        _string = null;
      } else if(constant is LNumber) {
        type = Type.NUMBER;
        _bool = false;
        number = (LNumber) constant;
        _string = null;
      } else if(constant is LString) {
        type = Type.STRING;
        _bool = false;
        number = null;
        _string = ((LString) constant).deref();
      } else {
        throw new ArgumentException("Illegal constant type: " + constant.ToString());
      }
    }
  
    public virtual void print(Decompiler d, Output @out, bool braced) {
      switch(type) {
        case Type.NIL:
          @out.print("nil");
          break;
        case Type.BOOLEAN:
          @out.print(_bool ? "true" : "false");
          break;
        case Type.NUMBER:
          @out.print(number.toPrintString(0));
          break;
        case Type.STRING:
          int newlines = 0;
          int unprintable = 0;
          bool rawstring = d.getConfiguration().rawstring;
          for(int i = 0; i < _string.Length; i++) { UnluacAbort.Check();
            char c = _string[i];
            if(c == '\n') {
              newlines++;
            } else if((c <= 31 && c != '\t') || c >= 127) {
              unprintable++;
            }
          }
          bool longString = (newlines > 1 || (newlines == 1 && _string.IndexOf('\n') != _string.Length - 1)); // heuristic
          longString = longString && unprintable == 0; // can't escape and for robustness, don't want to allow non-ASCII output
          longString = longString && !_string.Contains("[[", StringComparison.Ordinal); // triggers compatibility error in 5.1 TODO: avoidable?
          if(d.function.header.version.usenestinglongstrings.get()) {
            longString = longString && !_string.Contains("]]", StringComparison.Ordinal) && !_string.EndsWith("]", StringComparison.Ordinal); // no piping TODO: allow proper nesting
          }
          if(longString) {
            int pipe = 0;
            string pipeString = "]]";
            string startPipeString = "]";
            while(_string.EndsWith(startPipeString, StringComparison.Ordinal) || _string.IndexOf(pipeString, StringComparison.Ordinal) >= 0) { UnluacAbort.Check();
              pipe++;
              pipeString = "]";
              int i = pipe;
              while(i-- > 0) pipeString += "=";
              startPipeString = pipeString;
              pipeString += "]";
            }
            if(braced) @out.print("(");
            @out.print("[");
            while(pipe-- > 0) @out.print("=");
            @out.print("[");
            int indent = @out.getIndentationLevel();
            @out.setIndentationLevel(0);
            @out.println();
            @out.print(_string);
            @out.print(pipeString);
            if(braced) @out.print(")");
            @out.setIndentationLevel(indent);
          } else {
            @out.print("\"");
            for(int i = 0; i < _string.Length; i++) { UnluacAbort.Check();
              char c = _string[i];
              if(c <= 31 || c >= 127) {
                if(c == 7) {
                  @out.print("\\a");
                } else if(c == 8) {
                  @out.print("\\b");
                } else if(c == 12) {
                  @out.print("\\f");
                } else if(c == 10) {
                  @out.print("\\n");
                } else if(c == 13) {
                  @out.print("\\r");
                } else if(c == 9) {
                  @out.print("\\t");
                } else if(c == 11) {
                  @out.print("\\v");
                } else if(!rawstring || c <= 127) {
                  string dec = JavaUtil.Str((int) c);
                  int len = dec.Length;
                  @out.print("\\");
                  while(len++ < 3) { UnluacAbort.Check();
                    @out.print("0");
                  }
                  @out.print(dec);
                } else {
                  @out.print(unchecked((sbyte)c));
                }
              } else if(c == 34) {
                @out.print("\\\"");
              } else if(c == 92) {
                @out.print("\\\\");
              } else {
                @out.print(c.ToString());
              }
            }
            @out.print("\"");
          }
          break;
        default:
          throw new InvalidOperationException();
      }
    }
  
    public virtual bool isNil() {
      return type == Type.NIL;
    }
  
    public virtual bool isBoolean() {
      return type == Type.BOOLEAN;
    }
  
    public virtual bool isNumber() {
      return type == Type.NUMBER;
    }
  
    public virtual bool isInteger() {
      return number.value() == JavaUtil.Round(number.value());
    }
  
    public virtual bool isNegative() {
      // Tricky to catch -0.0 here
      return JavaUtil.DoubleToString(number.value()).StartsWith("-", StringComparison.Ordinal);
    }
  
    public virtual int asInteger() {
      if(!isInteger()) {
        throw new InvalidOperationException();
      }
      return JavaUtil.D2I(number.value());
    }
  
    public virtual bool isString() {
      return type == Type.STRING;
    }
  
    public virtual bool isIdentifierPermissive(Version version) {
      if(!isString() || version.isReserved(_string)) {
        return false;
      }
      if(_string.Length == 0) {
        return false;
      }
      char start = _string[0];
      if(char.IsDigit(start) && start != ' ' && !char.IsLetter(start)) {
        return false;
      }
      return true;
    }
  
    public virtual bool isIdentifier(Version version) {
      if(!isIdentifierPermissive(version)) {
        return false;
      }
      char start = _string[0];
      if(start != '_' && !char.IsLetter(start)) {
        return false;
      }
      for(int i = 1; i < _string.Length; i++) { UnluacAbort.Check();
        char next = _string[i];
        if(char.IsLetter(next)) {
          continue;
        }
        if(char.IsDigit(next)) {
          continue;
        }
        if(next == '_') {
          continue;
        }
        return false;
      }
      return true;
    }
  
    public virtual string asName() {
      if(type != Type.STRING) {
        throw new InvalidOperationException();
      }
      return _string;
    }
  
  }
}
