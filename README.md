# Landing Coach

A small box that sits on top of Microsoft Flight Simulator 2024 and coaches Cessna 172 and 737 MAX landings. It only reads from the sim and never moves a control. For simulation only, not real flying.

The app updates itself from this repo. To publish a new version, raise `Version` in `src/Updater.cs`, run `python release.py`, and push to `main`.

`SimConnect.dll` belongs to Microsoft and isn't included here. A new install needs a copy next to the start file.

Targets come from the makers' data first (Cessna 172S handbook, Boeing), then the FAA Airplane Flying Handbook (chapters 8, 9 and 16) and FAA aircraft database. See `src/Plane.cs` for each number and its source. Runway data is from OurAirports (public domain).
