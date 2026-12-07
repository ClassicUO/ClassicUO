# Experimental Linux x64 distribution

Use .NET SDK 10, a NativeAOT toolchain and the repository's recursive submodules. From any working directory, run:

```sh
bash /path/to/ClassicUO/scripts/build-naot.sh /path/to/output
```

Omit the output argument to use `bin/dist` in this checkout. The script publishes the existing net472 bootstrap and net10 NativeAOT shared client; it also includes `prepare-linux.py` and its versioned `prepare-linux-manifest.json` in the Linux distribution. Set `CLASSICUO_ARTIFACTS_PATH` to an absolute directory to isolate build intermediates. Initialize submodules recursively before building. NativeAOT and NuGet prerequisites are needed; package vulnerability warnings should be reviewed separately.

## Optional Razor/Mono integration

With all affected processes stopped, prepare a supported distribution explicitly:

```sh
python3 /path/to/output/prepare-linux.py /path/to/output
python3 /path/to/output/prepare-linux.py --check /path/to/output
```

The read-only check never prepares or recovers a distribution. Preparation accepts only the exact hashes in the adjacent versioned manifest; updating the supported artifacts requires reviewing that manifest. It refuses unknown versions, unsafe links and conflicting existing files. It creates native library aliases and a local Mono configuration, moves the bundled System.dll and System.Numerics.dll to `.mono-dist-backup` files, and saves the original launcher as `ClassicUO.razor-backup`. A rebuild can overwrite the prepared state.

The helper rolls back handled preparation errors when it can verify ownership and unchanged contents. If interrupted, stop all related processes and run `python3 /path/to/output/prepare-linux.py --recover /path/to/output`. A completed preparation interrupted during marker cleanup remains prepared; recovery finishes that cleanup instead. Recovery refuses conflicting or modified resources and leaves them for inspection; do not overwrite existing originals. An incomplete or damaged transaction journal or an unanchored temporary file, including a partially written file, requires manual inspection; recovery will not delete files whose ownership it cannot establish. An unmarked empty directory can remain if interruption occurred while it was being created. No recovery runs automatically during `--check`, SIGKILL or power loss. For a previously completed distribution without an interrupted transaction, use the retained backups and verify each original, backup and alias manually; System.Numerics.dll must match SHA-256 `9d7feded918a419a44ba265f7434fb43a2560db3763c10479b34155e8aa30d77` before restoring it, and may be incompatible with Mono/IronPython.

Run `python3 -B -m unittest -v scripts.test_prepare_linux` from the repository root for isolated preparation tests. To include the NativeAOT publish and check that existing `bin/Release` contents are unchanged, set `CLASSICUO_TEST_REAL_PUBLISH=1` for that command; this requires the build prerequisites and can restore packages. Neither test launches ClassicUO or validates the integration at runtime.
