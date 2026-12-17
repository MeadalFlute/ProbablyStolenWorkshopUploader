# Third-Party Notices

## CodeKicker.BBCode

The BBCode editor preview uses the unmodified `CodeKicker.BBCode.dll` from
NuGet package `CodeKicker.BBCode-NETStandard` version 5.0.0.
The editor interface and Steam-to-TMP preview adapter are part of this uploader.

- Original author and required attribution: CodeKicker, <http://codekicker.de/>.
- Package: <https://www.nuget.org/packages/CodeKicker.BBCode-NETStandard/5.0.0>
- Maintained fork: <https://github.com/WojciechKrysiak/CodeKicker.BBCode-Mod>
- Earlier modifications credited by the package: <https://github.com/Pablissimo/CodeKicker.BBCode-Mod>
- Upstream license: <https://github.com/WojciechKrysiak/CodeKicker.BBCode-Mod/blob/master/LICENCE>

The upstream LICENSE/README and NuGet license URL identify the MIT license.
Its full copyright and permission notice is included in
`licenses/CodeKicker.BBCode.txt`. The package copyright metadata and inherited
source comments also retain the following notice; it is preserved here:

> In order to use this library, we require a link to http://codekicker.de/ from you.
> Licensed unter the Creative Commons Attribution 3.0 Licence:
> http://creativecommons.org/licenses/by/3.0/.

Creative Commons Attribution 3.0 license and legal text:
<https://creativecommons.org/licenses/by/3.0/> and
<https://creativecommons.org/licenses/by/3.0/legalcode>.

## Lucide Toolbar Icons

The toolbar/check/pagination icons are rasterized from Lucide 1.8.0 (ISC).
Some icons originate in Feather (MIT). Both notices are preserved verbatim
in `licenses/Lucide.txt`. The 72px PNGs are embedded in the mod DLL; neither
Lucide JavaScript nor a browser runtime is required in the game.

Project: <https://lucide.dev>, <https://github.com/lucide-icons/lucide>.
The source package includes `scripts/BuildIcons.cjs` to regenerate the assets
using the `lucide` and `sharp` Node packages.

## Functional Reference

BAKAOLC/STS2-WorkshopUploaderMod (AGPL-3.0):
<https://github.com/BAKAOLC/STS2-WorkshopUploaderMod>,
research commit `8970c70e215aa0371949303a32655fea9450930c`.
It informed functional design. No source code or resources from it are included
in this independently authored Unity/IMod implementation.
The uploader's AGPL-3.0 license does not license any artwork derived from that project.

The Studio STS2 moderation lookup uses Mega Crit's public review protocol and
compatible upload receipts. Functional references:
<https://github.com/megacrit/sts2-mod-uploader> and
<https://github.com/BAKAOLC/STS2-WorkshopUploaderMod/blob/main/Workshop/WorkshopReviewService.cs>.

## User-Provided Runtimes

Unity, TMPro, Harmony, Newtonsoft.Json and Steamworks.NET are referenced from
the user's game installation and are not redistributed in these packages.
Their respective licenses and ownership are unchanged.
