using System.IO.Ports;
using System.Text;
using PlotterLink;

namespace PlotterChecker
{
    public enum Outcome { Good, WrongMove, Nothing }

    public class Attempt { public int Baud; public Handshake Flow; public Attempt(int b, Handshake f) { Baud = b; Flow = f; } }

    /// <summary>The test square, and what to try when it does not come out.</summary>
    public static class TestPlan
    {
        // 40 units = 1 mm. Starts and ends at the origin the operator set, like the square in CutToolPro.
        // No speed or force: some Redsail machines take those only from their own panel.
        public const string Square = "IN;PA;PU0,0;PD400,0;PD400,400;PD0,400;PD0,0;PU0,0;";
        public static byte[] SquareBytes { get { return Encoding.ASCII.GetBytes(Square); } }

        // 9600 is in the Redsail manual. The older MYCut software uses 38400 for most of its machines.
        public static readonly Attempt[] Serial =
        {
            new Attempt(9600, Handshake.None), new Attempt(38400, Handshake.None),
            new Attempt(9600, Handshake.RequestToSend), new Attempt(38400, Handshake.RequestToSend)
        };

        /// <summary>The next settings to try after these, or null at the end of the list.</summary>
        public static Attempt Next(int baud, Handshake flow)
        {
            for (int i = 0; i < Serial.Length; i++)
                if (Serial[i].Baud == baud && Serial[i].Flow == flow) return i + 1 < Serial.Length ? Serial[i + 1] : null;
            return Serial[0];
        }

        public static string Advice(Outcome o, PortKind kind, Attempt next, bool hasPrinter)
        {
            if (o == Outcome.Good) return "This plotter works. Save the report, because it records the settings that worked.";
            if (kind == PortKind.Serial && next != null)
                return (o == Outcome.WrongMove ? "The plotter received something it could not read, which usually means a different speed. " : "")
                    + "I have changed the settings to " + Describe(next) + ". Press Cut test square to try again.";
            string panel = o == Outcome.WrongMove
                ? "Check on the plotter's panel that the language is HPGL and the step size is 0.025 mm. "
                : "Check that the plotter is online and not paused, then switch it off and on. ";
            if (kind == PortKind.UsbPrinter && hasPrinter)
                return panel + "You can also tick \"Send through the Windows printer\" and try again.";
            return panel + "If it still fails, save the report and send it to the person who gave you this program.";
        }

        public static string Describe(Attempt a)
        {
            return "speed " + a.Baud + ", flow control " + (a.Flow == Handshake.None ? "none" : a.Flow == Handshake.RequestToSend ? "hardware" : "software");
        }
    }
}
