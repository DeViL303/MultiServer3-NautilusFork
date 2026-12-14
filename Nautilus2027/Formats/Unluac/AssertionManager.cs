// C# port of unluac (https://sourceforge.net/projects/unluac/, git mirror commit b10935c, 2023-12-24).
// Copyright (c) 2011-2020 tehtmi, with portions Copyright (c) 2014 Thomas Klaeger. MIT licence: see LICENSE-unluac.txt.
// Ported for Nautilus; behaviour must stay byte-identical to the Java original (see the differential tests).
using System;
using System.Collections.Generic;
using System.Text;

namespace Nautilus2027.Unluac
{
  public class AssertionManager {

  	public static bool assertCritical(bool condition, string message) {
  		if(condition) {
  			// okay
  		} else {
  			critical(message);
  		}
  		return condition;
  	}
	
  	public static void critical(string message) {
  		throw new InvalidOperationException(message);
  	}
	
  	//static only
  	private AssertionManager() {}
	
  }
}
