# LiteMonitor Personal 1.3.8 (development)

- GPU.Load: Windows GPU Engine utilization, grouped by selected adapter LUID and physical engine. Sum process contributions on each engine, then choose the busiest engine (0–100%). This is a PDH approximation of Task Manager's policy, not an assertion of bit-identical kernel sampling.
- Map the configured LHM adapter using the PnP display device interface; Intel discrete PCI IDs require an unambiguous match. Ambiguous or unavailable data falls back only to a sensor from the selected adapter; unavailable data displays --.
- Reuse the existing hardware sample loop, with a single reusable native PDH query and buffer; no extra timer or dependency. GPU.Load displays the current sample without extra UI smoothing. Hardware details title identifies the active source and selected GPU.
- CPU, RAM, temperature, VRAM, network, disk and autostart behavior unchanged.
- Windows CI includes deterministic tests of aggregation, selection filtering, malformed/invalid data, and Intel/PnP identity matching. Physical hardware comparison remains required.
