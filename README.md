# Landing Coach

A small box that sits on top of Microsoft Flight Simulator 2024 and coaches runway landings in the stock airplanes (no helicopters, balloons, gliders or flying boats without wheels). It only reads from the sim and never moves a control. For simulation only, not real flying.

The app updates itself from this repo. To publish a new version, raise `Version` in `src/Updater.cs`, run `python release.py`, and push to `main`.

`SimConnect.dll` belongs to Microsoft and isn't included here. A new install needs a copy next to the start file.

Targets come from the makers' data first (Cessna 172S handbook, Boeing), then the FAA Airplane Flying Handbook (chapters 8, 9 and 16) and FAA aircraft database. The Cessna 172 and 737 MAX have full profiles in `src/Plane.cs`. Every other plane's landing speed and its source is in `planes.txt`. Where no published figure was found, the coach uses the FAA's 1.3 x stall speed and marks the number with ~. Runway data is from OurAirports (public domain). Where it has no runway end positions, the runway is estimated from the airport center, length and runway number, then corrected after the first landing.
