// SPDX-License-Identifier: MIT

using GISharp.Lib.GIRepository;
using NUnit.Framework;

// no namespace, so that this applies to all tests in the assembly
#pragma warning disable CA1050

public class Setup : GISharp.Test.Setup
{
    [OneTimeSetUp]
    public void SetupRepository()
    {
        Repository.Default.Require("Gdk", "4.0");
    }
}
#pragma warning restore CA1050
