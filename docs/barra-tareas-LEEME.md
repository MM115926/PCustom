# Barra de tareas propia (dock) — LÉEME

## Estado actual

La barra está **desactivada**. En las pruebas de fallo (Task 17) falló el simulacro "ventana cerrada
desde fuera": `taskkill /PID <pid>` (sin `/F`) cerró la ventana `Shell_TrayWnd` que crea ManagedShell
dentro de PCustom, no la ventana del dock, así que PCustom no restauró la barra de Windows y siguió
oculta hasta ejecutar el script de rescate. Hay que corregirlo antes de activarla.

## Cómo activarla o desactivarla

- Ajustes del widget → "Barra de tareas propia". Al desactivarla, la barra de Windows vuelve al instante.
- Con PCustom cerrado también se puede usar
  `powershell -ExecutionPolicy Bypass -File C:\Users\mlara\Music\PCustom\scripts\dock-enable.ps1`
  (añade `-Off` para desactivarla).

## Qué comprobar con el ratón (no se puede automatizar)

1. Lleva el ratón al borde inferior del monitor principal y déjalo quieto: la barra sube en unos 0,2 s;
   al salir de ella, baja.
2. Clic en una app abierta que no está delante: pasa al frente. Otro clic: se minimiza. Con varias
   ventanas de la misma app, cada clic cambia a la siguiente.
3. Clic en una app anclada cerrada: se abre. Clic central: nueva instancia. Clic derecho: menú
   Anclar/Desanclar y Cerrar ventana.
4. Bandeja: clic izquierdo y derecho en OneDrive y en el volumen; el menú aparece junto al icono y la
   barra no se esconde mientras está abierto. La flecha `^` muestra la fila de iconos ocultos.
5. El botón Inicio abre el menú Inicio; el reloj abre el centro de notificaciones.
6. Una ventana maximizada no esconde ni la barra ni el widget; un juego o vídeo a pantalla completa sí.
7. Ajustes del widget → "Barra de tareas propia" desactivado: la barra de Windows vuelve al instante.

## Si desaparece la barra de Windows y no está la de PCustom

1. Win+R y ejecuta:
   `powershell -ExecutionPolicy Bypass -File C:\Users\mlara\Music\PCustom\scripts\restore-taskbar.ps1`
   Si sigue sin aparecer, repite añadiendo `-RestartExplorer` al final.
2. Alternativa: `PCustom.App.exe --restore-taskbar`
   (por ejemplo `C:\Users\mlara\Music\PCustom\artifacts\pkg\PCustom.App.exe --restore-taskbar`).
3. Último recurso: Ctrl+Mayús+Esc (Administrador de tareas) → buscar "Explorador de Windows" →
   clic derecho → Reiniciar. Si no aparece: Archivo → Ejecutar nueva tarea → `explorer.exe`.
4. Manual: Configuración > Personalización > Barra de tareas > Comportamientos de la barra de tareas >
   desmarcar "Ocultar automáticamente la barra de tareas".
