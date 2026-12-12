# How a frame reaches the display

This page is the target of the app's **Learn more** button next to the presentation check (ADR-0018).

![Every route a frame can take](images/presentation-path.svg)

A game hands each finished frame to Windows through a *swap chain*. What happens next decides how much delay the
Desktop Window Manager (DWM) adds:

1. **Swap chain.** Modern games use the *flip model*: Windows can show the game's buffer as it is. Old games use
   *BitBlt*: the frame is copied first.
2. **Window mode.** Exclusive fullscreen, borderless fullscreen or a window.
3. **Windows layer.** *Fullscreen Optimizations* turn exclusive fullscreen into a flip-model path; with them disabled
   the game owns the display (*Hardware: Legacy Flip*). On Windows 11, *Optimizations for windowed games* upgrade
   BitBlt games in a window or borderless to the flip model. Without either, a BitBlt game is always copied and
   composed.
4. **MPO.** A multiplane overlay is an extra scan-out plane in the GPU. With a free plane the game can flip straight
   to the display even when its window does not cover the whole screen or is scaled.
5. **DirectFlip.** When the conditions hold (buffer matches the screen or fits a plane, nothing drawn on top), DWM
   steps aside and the game's frame is scanned out directly.

The result is the *present mode* that PresentMon reports and that zSets shows:

| Present mode | What it means | |
| --- | --- | --- |
| Hardware Composed: Independent Flip | DirectFlip on an MPO plane | Best |
| Hardware: Independent Flip | DirectFlip on the primary plane | Best |
| Hardware: Legacy Flip | Old exclusive fullscreen | Fine |
| Composed: Flip | DWM composes the frame | One frame of extra delay is common |
| Composed: Copy with GPU/CPU GDI | Frame copied, then composed | Worst |

## Your game's path

zSets highlights the route it could confirm and greys out the steps it could not see:

![Example: best case](images/presentation-path-example-good.svg)

![Example: composed](images/presentation-path-example-composed.svg)

| Step | How zSets knows |
| --- | --- |
| Present mode | PresentMon, 5 seconds on the game's process |
| Swap chain | Implied: GDI copy modes mean BitBlt; every other mode means flip model or an upgraded BitBlt |
| Window mode | The game's main window against its monitor (covers the screen, has borders); Legacy Flip means exclusive fullscreen |
| MPO | Plane count of that monitor and the MPO registry values |
| DirectFlip | Implied by the present mode |

## When the game is composed

Common causes, most likely first: an overlay hooked into the game (Discord, some recording tools), the game is in a
window that does not cover the screen, GPU or display scaling, HDR or 10-bit output in SDR, MPO turned off or not
offered on that display, Fullscreen Optimizations or windowed optimizations disabled for the game.

## Further reading

- Special K wiki: [SwapChain Science](https://wiki.special-k.info/en/SwapChain) and
  [Presentation Model](https://wiki.special-k.info/presentation-model), whose diagrams inspired this page
- [PresentMon console README](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md)
- [For best performance, use DXGI flip model (Microsoft)](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/for-best-performance--use-dxgi-flip-model)
