# Experimental Linux x64 distribution

Use .NET SDK 10, a NativeAOT toolchain and the repository's recursive submodules. From any working directory, run:

```sh
bash /path/to/ClassicUO/scripts/build-naot.sh /path/to/output
```

Omit the output argument to use `bin/dist` in this checkout. The script publishes the existing net472 bootstrap and net10 NativeAOT shared client; it also includes `prepare-linux.py` in the Linux distribution. Set `CLASSICUO_ARTIFACTS_PATH` to an absolute directory to isolate build intermediates. Initialize submodules recursively before building. NativeAOT and NuGet prerequisites are needed; package vulnerability warnings should be reviewed separately.

## Optional Razor/Mono integration

With all affected processes stopped, prepare a supported distribution explicitly:

```sh
python3 /path/to/output/prepare-linux.py /path/to/output
python3 /path/to/output/prepare-linux.py --check /path/to/output
```

The read-only check never prepares a distribution. Preparation accepts only the exact tested bootstrap and System DLL hashes; it refuses unknown versions, unsafe links and conflicting existing files. It creates native library aliases and a local Mono configuration, moves the bundled System.dll and System.Numerics.dll to `.mono-dist-backup` files, and saves the original launcher as `ClassicUO.razor-backup`. A rebuild can overwrite the prepared state. After an error, inspect changes and backups before retrying.

For rollback, stop all related processes and verify each backup, original and alias before restoring; never overwrite a present original. In particular the original System.Numerics.dll SHA-256 is `9d7feded918a419a44ba265f7434fb43a2560db3763c10479b34155e8aa30d77`. Restore it only when the original is absent and its backup matches that hash; it may be incompatible with the system Mono/IronPython integration. Remove only aliases and config known to have been created by preparation.

Run `python3 -B -m unittest -v scripts.test_prepare_linux` from the repository root for isolated preparation tests. To include the NativeAOT publish and check that existing `bin/Release` contents are unchanged, set `CLASSICUO_TEST_REAL_PUBLISH=1` for that command; this requires the build prerequisites and can restore packages. Neither test launches ClassicUO or validates the integration at runtime.
