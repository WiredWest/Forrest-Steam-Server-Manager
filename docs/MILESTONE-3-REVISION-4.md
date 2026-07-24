# Milestone 3 Revision 4

## Named-pipe protocol correction

The desktop application and Windows service previously used newline-delimited JSON while the shared JSON serializer was configured to produce indented, multi-line output. The service therefore read only the first line (`{`) and rejected every request as incomplete JSON even though the Windows service itself was healthy and running.

Revision 4 replaces newline framing with a binary length-prefixed protocol:

- 4-byte little-endian payload length
- exact payload reads
- 64 MB safety limit
- clear truncated-stream errors
- support for indented JSON, nested objects, and strings containing newlines

The service self-test now performs an IPC framing round trip in addition to validating SQLite and the bundled game profiles. Version: 0.3.4.
