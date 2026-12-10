# Dynamic Island para Windows 11

Una cápsula flotante con reloj, reproducción multimedia y un temporizador de concentración. Está escrita en C# y WPF. La demo pública de Bloom sirvió como referencia visual y el proyecto usa código y gráficos propios. Funciona sin permisos de administrador ni telemetría.

## Uso

- La isla está pegada al borde superior del monitor principal. Hacé clic en la cápsula para abrir el calendario. El calendario muestra el mes local, resalta hoy y permite cambiar de mes.
- Usá **Ctrl + Alt + I** o **Abrir isla** desde el icono de bandeja para abrirla con el teclado. Usá **Esc** para plegarla cuando la isla tenga el foco. Cuando está expandida, hacé clic en cualquier parte de la franja superior para plegarla. También podés plegarla alejando el cursor.
- Durante la reproducción, hacé clic en la portada o el icono musical de la derecha de la cápsula compacta para abrir el reproductor. Los botones disponibles dependen de lo que admita el reproductor.
- En el reproductor expandido, pasá el cursor sobre el altavoz para mostrar el volumen. El deslizador ajusta la aplicación en el mezclador de Windows cuando hay una sesión de audio local.
- El temporizador de concentración está junto al calendario. Elegí 5, 15, 25 o 50 minutos debajo de la cuenta. Para otra duración, hacé clic en la cuenta, escribí los minutos e iniciá la sesión. La app recuerda los minutos de la última sesión que iniciaste. La cuenta se ve en la cápsula mientras está visible y al terminar suena un aviso breve de dos notas.
- Cuando una ventana activa cubre la zona de la isla, esta se repliega a una marca opaca en el borde superior. Pasá el cursor sobre la marca para desplegar la cápsula. Usá **Salir** desde la bandeja para cerrar la app.
- En **Isla siempre visible…**, desde el menú de la bandeja, elegí las aplicaciones que mantienen visible la isla aunque ocupen su zona. ChatGPT, el Explorador de archivos, Zen y Terminal vienen marcados.

## Desarrollo

Desde la raíz del repositorio, con Windows 11 y el SDK de .NET 10:

~~~powershell
dotnet run --project .\src\DynamicIsland
~~~

Para generar la versión portable de Windows x64 con .NET incluido:

~~~powershell
dotnet publish .\src\DynamicIsland -c Release -r win-x64 --self-contained true -o .\artifacts\portable-win-x64
~~~

Abrí DynamicIsland.exe desde la carpeta publicada. Si la compartís, incluí la carpeta completa.

## Inicio automático

Para abrir la isla al iniciar sesión, poné un acceso directo al ejecutable portable en la carpeta de inicio de tu usuario de Windows (shell:startup). Si movés la carpeta portable, actualizá el destino del acceso directo.

## Diseño

La cápsula tiene silueta de notch, con el reloj centrado, el estado de reproducción a la izquierda y la portada a la derecha. El fondo negro tiene 60 % de opacidad cuando está compacta, 85 % cuando se amplía y 100 % cuando se repliega a la marca. El texto permanece opaco. Las barras se mueven durante la reproducción y desaparecen al pausar. La isla anima su aparición, sus cambios de tamaño y el cambio entre vistas. El temporizador ocupa el centro durante una sesión de concentración.

La interfaz usa Inter, distribuida con la licencia SIL Open Font License 1.1 incluida en la carpeta Fonts.
