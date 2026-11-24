using System;
using System.Collections.Generic;
using System.Text;

namespace Roundtable_Hold_SCADA_HMI.Source.Forge
{
    internal class ForgeConfiguration
    {
        // Above this temperature is a Warning (800 itself is still Normal).
        public int Temp_warning = 800;

        // At or above this temperature is Critical.
        public int Temp_critical = 850;

    }

}
