# Milestone 5 Revision 1 — WPF Button Template Compile Fix

This revision corrects the two `MC4111` XAML compiler errors in the install-button templates.

- The pressed-state triggers now target the named border elements that are in the control-template namescope.
- Scale transforms are assigned through the border `RenderTransform` property instead of targeting named `ScaleTransform` objects.
- The amber hover, darker pressed state, visible depression, and `Opening installer…` feedback remain intact.
- Version increased to 0.5.1.
