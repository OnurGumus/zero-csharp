// catch { new object(); }
Console.WriteLine("typeof(int).GetProperties()");
#if !ZERO
Console.WriteLine(typeof(int).GetProperties());
#endif
