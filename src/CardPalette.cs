using System.Drawing;

namespace Kite {
internal enum CardTheme { Dusk, Snow, Ocean, Celadon }

// Shared by the chooser, the three card renderers and their redraw caches.
// Theme names on disk are independent of translated labels and display order.
internal sealed class CardPalette {
    internal CardTheme Theme;
    internal string Name;
    internal bool Light;
    internal Color Base,Start,End,Ink,Dim,Accent,OnAccent,Ram,DockInk,Hover;
    internal Color Wing,Fold,Paper,Tip,OrbitDot;
    internal Color MoonBase,MoonInk,MoonDim,Star,Glow,Orbit,Shade,MoonEnd,Maria;
    internal Color[] Sky,Ridges;
    internal byte Alpha {get{return Light?(byte)243:(byte)230;}}
    static Color C(int value){return Art.C(value);}
    static readonly CardPalette[] palettes={
        new CardPalette{
            Theme=CardTheme.Dusk,Name="暮紫",
            Base=C(0x29233E),Start=C(0x302848),End=C(0x211E39),
            Ink=Color.White,Dim=C(0xE3DAF6),Accent=C(0xD6C1FF),OnAccent=C(0x302149),Ram=C(0x90E0DF),
            DockInk=Color.White,Hover=C(0xEDE7FF),
            Wing=C(0xCEC3FF),Fold=C(0x8DE4FF),Paper=Color.White,Tip=C(0xF4C5F5),
            MoonBase=C(0x29233E),MoonInk=C(0xFFFDF9),MoonDim=C(0xDDD9FE),Star=C(0xE0E6FF),
            Glow=C(0xBDBAFF),Orbit=C(0xE9DAFF),Shade=C(0x353159),MoonEnd=C(0xD0D6FF),Maria=C(0x847BB9),
            Sky=new[]{C(0x201D40),C(0x2C2852),C(0x494074),C(0xA784BD),C(0x704F9D)},
            Ridges=new[]{C(0x74649C),C(0x50457C),C(0x393466),C(0x211F42)}
        },
        new CardPalette{
            Theme=CardTheme.Snow,Name="浅雪",Light=true,
            Base=C(0xF6F3FF),Start=C(0xFFFBFF),End=C(0xEEE9FF),
            Ink=C(0x2F2847),Dim=C(0x685D82),Accent=C(0x7060BD),OnAccent=Color.White,Ram=C(0x268F9F),
            DockInk=C(0x201B38),Hover=C(0x654FC0),
            Wing=C(0x8271DE),Fold=C(0x51419D),Paper=C(0x6555B7),Tip=C(0x8271DE),OrbitDot=C(0x8573B5),
            MoonBase=C(0xE7E4FF),MoonInk=C(0x38325F),MoonDim=C(0x554D81),Star=C(0x6051B6),
            Glow=Color.White,Orbit=C(0x7664B8),Shade=C(0x817BBC),MoonEnd=C(0xFFF2CF),Maria=C(0xC39672),
            Sky=new[]{C(0xC6C9F9),C(0xE7E4FF),C(0xFBEEFF),C(0xFFDAD8),C(0xB6B9F0)},
            Ridges=new[]{C(0xC2B8E8),C(0xA59CD6),C(0x847FC0),C(0x575589)}
        },
        new CardPalette{
            Theme=CardTheme.Ocean,Name="深海",
            Base=C(0x192D43),Start=C(0x203E59),End=C(0x102238),
            Ink=C(0xF2FBFF),Dim=C(0xBFDCEE),Accent=C(0x83D9FF),OnAccent=C(0x102D42),Ram=C(0x7DE4C6),
            DockInk=C(0xF2FBFF),Hover=C(0xABE6FF),
            Wing=C(0x83D9FF),Fold=C(0x7DE4C6),Paper=Color.White,Tip=C(0x7DE4C6),
            MoonBase=C(0x192D43),MoonInk=C(0xF3FBFF),MoonDim=C(0xC7E8FA),Star=C(0xBAECFF),
            Glow=C(0x83D9FF),Orbit=C(0xBAEEFF),Shade=C(0x1C405F),MoonEnd=C(0xADDEFF),Maria=C(0x548FB8),
            Sky=new[]{C(0x0D2039),C(0x173B59),C(0x225778),C(0x65B9C7),C(0x255980)},
            Ridges=new[]{C(0x427D97),C(0x295B77),C(0x173E5B),C(0x0C233B)}
        },
        new CardPalette{
            Theme=CardTheme.Celadon,Name="青瓷",Light=true,
            Base=C(0xE6F3EF),Start=C(0xF4FCF8),End=C(0xD6EDE6),
            Ink=C(0x163E38),Dim=C(0x406961),Accent=C(0x187668),OnAccent=Color.White,Ram=C(0x347BA2),
            DockInk=C(0x103C36),Hover=C(0x187668),
            Wing=C(0x46A795),Fold=C(0x163E38),Paper=C(0x187668),Tip=C(0x46A795),OrbitDot=C(0x398C80),
            MoonBase=C(0xD7EFE7),MoonInk=C(0x143F3A),MoonDim=C(0x34615C),Star=C(0x267467),
            Glow=Color.White,Orbit=C(0x398C80),Shade=C(0x65A69D),MoonEnd=C(0xFFEDC2),Maria=C(0xBB996A),
            Sky=new[]{C(0xAEDBD4),C(0xD7EFE7),C(0xF2F8E8),C(0xFFE5BE),C(0xB5DED1)},
            Ridges=new[]{C(0xA2D0C0),C(0x74B3A7),C(0x4C9388),C(0x245E59)}
        }
    };
    internal static CardPalette For(CardTheme theme){return palettes[(int)theme];}
    internal static int Count {get{return palettes.Length;}}
    internal static CardTheme? Parse(string name){
        foreach(var p in palettes)if(string.Equals(p.Theme.ToString(),name,System.StringComparison.OrdinalIgnoreCase))return p.Theme;
        return null;
    }
}
}
