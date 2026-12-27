// Each argument is a comma-separated row of whole numbers.
// ./run.sh LineSums 12,8,5 3,oops,4 9,2
using System;
using System.Text;

namespace LineSumsSample;

public static class Program
{
    public static void Main(string[] args)
    {
        if (args.Length == 0)
            args = ["12,8,5", "3,oops,4", "9,2"];

        foreach (string row in args)
            PrintSum(row);
    }

    static void PrintSum(string row)
    {
#if !ZERO
        // SAFETY: direct bflat builds leave the lifetime check to us.
        unsafe
#endif
        {
            // The fields, builder and result all go away after this row.
            using var scope = Temporary.Open();
            var text = new StringBuilder();
            long sum = 0;
            foreach (string field in row.Split(','))
            {
                if (!int.TryParse(field, out int n))
                {
                    Console.WriteLine($"Invalid number in {row}: '{field}'");
                    return;
                }
                if (text.Length > 0)
                    text.Append(" + ");
                text.Append(n);
                sum += n;
            }
            text.Append(" = ").Append(sum);
            Console.WriteLine(text.ToString());
        }
    }
}
