// catch { new object(); }
Console.WriteLine("typeof(int).GetProperties()");
#if !ZERO
Console.WriteLine(typeof(int).GetProperties());
#endif
try { Console.WriteLine(int.Parse("1")); }
catch (FormatException) { Console.WriteLine("no"); }
finally { Console.WriteLine("done"); }
