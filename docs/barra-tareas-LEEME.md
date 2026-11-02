# Barra de tareas propia (dock) — LÉEME

## Estado actual

Los simulacros de fallo (Task 17) **pasan todos** desde el 2 de noviembre de 2026, incluido el que
fallaba: `taskkill /PID <pid>` (sin `/F`) cerraba solo la ventana `Shell_TrayWnd` de ManagedShell y la
barra de Windows seguía oculta. Ahora, si cualquiera de las ventanas de PCustom (la bandeja, el dock o
el widget) se cierra desde fuera, PCustom devuelve la barra de Windows y se cierra de forma ordenada.

La barra propia está ahora **desactivada**: se activó para ti (Task 18) y a los pocos segundos se
desactivó desde Ajustes en este PC. Si fuiste tú y quieres usarla, actívala con el interruptor de
abajo; la barra de Windows se oculta en ese momento.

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
