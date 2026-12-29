#:property AllowUnsafeBlocks=true
#:property PublishAot=false
using System;
using System.Runtime.InteropServices;

nint library = NativeLibrary.Load(args[0]);
unsafe
{
    var price = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "shop_price");
    Console.WriteLine("price " + price());
    var total = (delegate* unmanaged<int, int>)NativeLibrary.GetExport(library, "shop_total");
    Console.WriteLine("total " + total(4));
}
