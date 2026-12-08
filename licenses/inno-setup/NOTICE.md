# Inno Setup presentation resources

AI-bot uses the already pinned Inno Setup 6.4.3 compiler (Tools.InnoSetup NuGet SHA-256 `9d67a2b1155ca5bc825475ceb907aa357c5feb42e474cfd5347eddeef5ad92a5`). The compiler's unmodified `Default.isl` supplies English standard messages. Its license is included here and is already bundled by the installer build.

The Chinese standard messages and AI-bot-specific bilingual messages in `resources/desktop-package-ui.json` are AI-bot's translations, compatible with that compiler's public message identifiers. Generated `.isl` files are plainly marked as AI-bot presentation translations, not official upstream translations. No third-party contributed translation was copied. Inno Setup copyright and terms are preserved in LICENSE.txt.

Source: <https://jrsoftware.org/> and <https://www.nuget.org/packages/Tools.InnoSetup/6.4.3>.
