# Protocol versioning

PCP1 header byte 4 is the major version. Removing/renaming a field, changing its
meaning, or adding a required field requires a new major. Unknown frame types and
unsupported major versions close the connection. Known JSON payloads may add
optional fields in the same major. Every parser must enforce the 16 MiB binary
payload cap before allocation/JSON parsing.
