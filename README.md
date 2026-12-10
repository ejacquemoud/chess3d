# Chess 3D

Chess 3D est une application d'échecs avec affichage 3D intégral, partie locale et jeu contre le CPU via Stockfish (10 niveaux de difficulté).
L'application est gratuite et open-source 😊

![Chess 3D](docs/screenshot.png)

## Fonctionnalités

- Plateau et pièces entièrement en 3D, caméra libre (clic droit + glisser pour tourner, molette pour zoomer)
- Partie à deux sur le même écran ou contre l'ordinateur (Stockfish, 10 niveaux), avec les Blancs ou les Noirs
- Interface moderne (Fluent / WPF-UI) : cartes joueurs avec pièces capturées et avantage matériel, historique des coups en notation algébrique, coups possibles mis en évidence
- Promotion, roque, prise en passant, détection de l'échec et mat, du pat et des nulles

## Installation

1. Installer le [runtime .NET 10 Desktop](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows x64)
2. Télécharger le zip de la [dernière version](https://github.com/ejacquemoud/chess3d/releases/latest), le décompresser et lancer `Chess3D.App.Wpf.exe`

## Crédits

- Modèles 3D : [Realistic 3D Chess Pieces (Blender)](https://sketchfab.com/3d-models/realistic-3d-chess-pieces-blender-fbb81d5dc8854f41b6e2db6673daefb3) - Licence CC Attribution
- Moteur de jeu CPU : [Stockfish](https://stockfishchess.org)
