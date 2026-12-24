# Hello Brutal Modern Vulkan
Based of Nicks the C++ Vulkan tutorials but implemented using C# and Brutal Framework.

![screenshot](Screenshot.png)

Still a work in progress

**Completed**: Display Triangle.    
**Completed**: Rendering Scenes.    
**Completed**: FPS Camera.  
**Completed**: Lighting.



- Brutal Framework: https://github.com/ahwootech/BRUTAL
- modern-vulkan: https://github.com/nickenchev/modern-vulkan
- constref playlist: https://youtube.com/playlist?list=PLe51gEr18GGithCIfyuh6B1oVkKISjpcw&si=xIb8NSsP6ytr0Y1a


## Run
```
dotnet run
```

## Controls
- ESC: release mouse and stop orbit/first mouse inputs
- ESC: if the mouse if free then this will exit the program
- MouseClick: inside the window will return you back to normal mouse controls

### Camera
- F7: toggle camera orbit/first person (default orbit)
- F11: toggle Fullscreen

#### Orbit Camera
- Mouse = orbit around target
- W: move towards target 
- S: move away from target 
- A: Orbit target left
- D: Orbit target right

#### First Person Camera
- Mouse = look around
- W: move forwards (cameras direction if in fly mode)
- S: move backwards (cameras direction if in fly mode)
- A: strafe left
- D: strafe right
- ` toggle fly mode

### Debug
- F2: Hot Reload & Recompile Shaders

## GLTF model samples
https://github.com/KhronosGroupArchives/glTF-Sample-Models/tree/main/2.0/Fox
