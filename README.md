# Landing Coach

A small box that sits on top of Microsoft Flight Simulator 2024 and coaches Cessna 172 landings. It only reads from the sim and never moves a control. For simulation only, not real flying.

The app updates itself from this repo. To publish a new version, raise `Version` in `src/Updater.cs`, run `python release.py`, and push to `main`.

`SimConnect.dll` belongs to Microsoft and isn't included here. A new install needs a copy next to the start file.

Rules follow the FAA Airplane Flying Handbook, chapter 9. Runway data is from OurAirports (public domain).
