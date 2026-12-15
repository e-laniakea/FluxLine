# Use the application's procedural renderer for every icon size.
$ErrorActionPreference = 'Stop'
$project=Split-Path -Parent $PSScriptRoot
if (-not ('Laniakea.IconPack' -as [type])) {
    $renderer=[IO.File]::ReadAllText((Join-Path $project 'ThemeIcon.cs'))
    $pack=@'
namespace Laniakea {
    using System.IO;
    public static class IconPack {
        static readonly int[] Sizes = {16, 20, 24, 32, 40, 48, 64, 128, 256};

        static byte[] Frame(int n,string browser) {
            using (var bmp=ThemeIcon.Render(n,true,false))
            using (var stream = new MemoryStream()) {
                if(n==20 || n==64 || n==128)
                    bmp.Save(Path.Combine(browser,"star"+n+".png"),ImageFormat.Png);
                if(n<128)return ThemeIcon.Dib(bmp);
                bmp.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        public static void Build(string assets,string browser) {
            var target=Path.Combine(assets,"icon.ico");
            using(var star=ThemeIcon.Render(512,true,false))
                star.Save(Path.Combine(assets,"star.png"),ImageFormat.Png);
            var frames = new byte[Sizes.Length][];
            for (int i = 0; i < Sizes.Length; i++)
                frames[i] = Frame(Sizes[i],browser);
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    ThemeIcon.WriteIcon(file,Sizes,frames);
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
'@
    Add-Type -ReferencedAssemblies 'System.dll','System.Drawing.dll' -TypeDefinition ($renderer + [Environment]::NewLine + $pack)
}
[Laniakea.IconPack]::Build($PSScriptRoot,(Join-Path $project 'browser'))
