# TwinSight Bulankotron sheet-straightener simulation

Open `Assets/TwinSight/Scenes/BulankotronLab.unity` and enter Play mode.

Controls:

- Click the electrical-cabinet door to open or close it.
- Click the yellow cabinet lever to switch main power on or off.
- Drag the yellow sheet-loading handwheel while stopped to tighten the coil grip.
- Press the single raised red START / STOP button to toggle the machine.
- Drag the physical LINE SPEED / RPM knob to change requested motor speed.
- The separate instructor panel exposes FAULT 1, FAULT 2, and FAULT 3.
- Click a machine component to highlight it and inspect its current status.
- Hold the right mouse button and drag to orbit.
- Use the mouse wheel to zoom.
- Press F to reset the camera.

Implemented in this stage:

- Physical operating interlocks: power and loading grip are required before start.
- Deterministic isolated, ready, accelerating, straightening, stopping, and stopped states.
- Motor shaft, fan, small pulley, large pulley, coil, three straightening rollers, and six roller gears move from the simulated RPM.
- Approximate pulley speed ratio based on the source model's pulley diameters.
- Sheet stock advances through the machine and finished flat sheets stack in the output box.
- The finishing heads cycle while material moves.
- A procedural 3D motor sound follows the motor speed.
- Mild-steel, aluminium, and stainless-steel process profiles define simulated grip and RPM recommendations.
- Fault 1 disconnects the cabinet control cable; Fault 2 creates a delayed sheet jam; Fault 3 simulates belt slip.
- Fault recovery is physical and safety-gated: stop the drive, wait for 0 RPM, and isolate cabinet power before manipulating a repair object.
- Cable fault: drag the replacement cable connector into the cabinet socket until it snaps in.
- Sheet jam: drag the visible skewed sheet into the green alignment guide and release it.
- Belt slip: the actual belt wobbles away from its seated pose and Disc 2 tilts left; grab the belt and place it back over the pulley grooves.
- Each recovery uses a pulsing translucent socket/ghost. It changes from amber to green near the valid pose, then eases position and rotation into an exact snap.
- Replacement-cable, jammed-sheet, drive-belt, lever, wheel, button, and RPM-knob interactions expose headset-independent hand-input bridges.
- Groq assistant displays transcript/answer text, injects a structured live machine-state snapshot, and calls the secure `GroqProxy` endpoint. The Groq key is never stored in Unity or the Quest APK.
- The desktop assistant panel includes a text field and ASK button for testing the same proxy path before headset speech input is connected.
- Selection colliders and inspection information for 347 components.
- Desktop inspection/status UI; all start, stop, power, cabinet, and loading actions are performed on the 3D machine.

The current process is an engineering prototype, not a manufacturer-certified training procedure. Fault scenarios, task scoring, and VR controller input are the next layers. Component identification is inferred from the model's Slovak names and geometry; it is not based on a manufacturer manual.
