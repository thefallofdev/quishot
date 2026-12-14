global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.IO;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using System.Windows.Media.Imaging;
global using System.Windows.Interop;
global using System.Windows.Threading;
global using Forms = System.Windows.Forms;
global using Drawing = System.Drawing;
global using RectI = System.Drawing.Rectangle;
global using PointI = System.Drawing.Point;

// Quishot imports only Windows components. Never resolve them from the
// launch directory, a capture folder or a user-controlled PATH entry.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
