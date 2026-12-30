module Png

open System
open System.IO
open System.IO.Compression
open System.Text

/// An 8-bit RGBA image, row-major, four bytes per pixel.
type Image = {
    Width: int
    Height: int
    Pixels: byte array
}

let private signature = [| 137uy; 80uy; 78uy; 71uy; 13uy; 10uy; 26uy; 10uy |]

let private crcTable =
    Array.init
        256
        (fun n ->
            let mutable c = uint32 n

            for _ in 0..7 do
                c <-
                    if (c &&& 1u) <> 0u then
                        0xEDB88320u ^^^ (c >>> 1)
                    else
                        c >>> 1

            c
        )

let private crc (data: byte[]) =
    let mutable c = 0xFFFFFFFFu

    for value in data do
        c <- crcTable[int ((c ^^^ uint32 value) &&& 0xFFu)] ^^^ (c >>> 8)

    c ^^^ 0xFFFFFFFFu

let private beUInt32 (value: uint32) = [| byte (value >>> 24); byte (value >>> 16); byte (value >>> 8); byte value |]

let private beInt (value: int) = beUInt32 (uint32 value)

let private readUInt32 (bytes: byte[]) offset =
    (uint32 bytes[offset] <<< 24)
    ||| (uint32 bytes[offset + 1] <<< 16)
    ||| (uint32 bytes[offset + 2] <<< 8)
    ||| uint32 bytes[offset + 3]

let private chunk (kind: string) (data: byte[]) =
    let name = Encoding.ASCII.GetBytes kind
    Array.concat [ beInt data.Length; name; data; beUInt32 (crc (Array.append name data)) ]

/// Encodes an RGBA image as a non-interlaced 8-bit PNG.
let encode (image: Image) : byte[] =
    let rowBytes = image.Width * 4
    let raw = Array.zeroCreate<byte> (image.Height * (rowBytes + 1))

    for y in 0 .. image.Height - 1 do
        let start = y * (rowBytes + 1)
        raw[start] <- 0uy
        Array.blit image.Pixels (y * rowBytes) raw (start + 1) rowBytes

    let compressed =
        use buffer = new MemoryStream ()
        use zlib = new ZLibStream (buffer, CompressionLevel.Optimal, leaveOpen = true)
        zlib.Write (raw, 0, raw.Length)
        zlib.Dispose ()
        buffer.ToArray ()

    let header =
        Array.concat [ beInt image.Width; beInt image.Height; [| 8uy; 6uy; 0uy; 0uy; 0uy |] ]

    Array.concat [ signature; chunk "IHDR" header; chunk "IDAT" compressed; chunk "IEND" [||] ]

let private predictor (filter: byte) (left: int) (up: int) (upLeft: int) =
    match filter with
    | 1uy -> left
    | 2uy -> up
    | 3uy -> (left + up) / 2
    | 4uy ->
        let p = left + up - upLeft
        let pa = abs (p - left)
        let pb = abs (p - up)
        let pc = abs (p - upLeft)

        if pa <= pb && pa <= pc then left
        elif pb <= pc then up
        else upLeft
    | _ -> 0

/// Decodes a non-interlaced 8-bit RGB or RGBA PNG into RGBA pixels.
let decode (bytes: byte[]) : Result<Image, string> =
    let hasSignature =
        bytes.Length >= 8
        && [ 0..7 ] |> List.forall (fun index -> bytes[index] = signature[index])

    if not hasSignature then
        Error "not a PNG file"
    else
        let idat = ResizeArray<byte> ()
        let mutable offset = 8
        let mutable header = None
        let mutable finished = false
        let mutable problem = None

        while not finished && problem.IsNone && offset + 8 <= bytes.Length do
            let length = int (readUInt32 bytes offset)
            let kind = Encoding.ASCII.GetString (bytes, offset + 4, 4)
            let start = offset + 8

            if start + length + 4 > bytes.Length then
                problem <- Some "truncated PNG chunk"
            else
                let data = bytes[start .. start + length - 1]

                match kind with
                | "IHDR" when length = 13 ->
                    header <- Some (int (readUInt32 data 0), int (readUInt32 data 4), data[8], data[9], data[12])
                | "IDAT" -> idat.AddRange data
                | "IEND" -> finished <- true
                | _ -> ()

                offset <- start + length + 4

        match problem, header with
        | Some message, _ -> Error message
        | _, None -> Error "PNG has no IHDR chunk"
        | None, Some (width, height, bitDepth, colorType, interlace) ->
            if bitDepth <> 8uy then
                Error $"PNG bit depth {bitDepth} is not supported (only 8)"
            elif colorType <> 6uy && colorType <> 2uy then
                Error $"PNG colour type {colorType} is not supported (only RGB and RGBA)"
            elif interlace <> 0uy then
                Error "interlaced PNG is not supported"
            elif width <= 0 || height <= 0 then
                Error "PNG has no pixels"
            else
                try
                    use input = new MemoryStream (idat.ToArray ())
                    use zlib = new ZLibStream (input, CompressionMode.Decompress)
                    use output = new MemoryStream ()
                    zlib.CopyTo output
                    let raw = output.ToArray ()
                    let channels = if colorType = 6uy then 4 else 3
                    let rowBytes = width * channels

                    if raw.Length <> height * (rowBytes + 1) then
                        Error $"PNG pixel data has {raw.Length} bytes, expected {height * (rowBytes + 1)}"
                    else
                        let filters = Array.init height (fun y -> raw[y * (rowBytes + 1)])

                        if filters |> Array.exists (fun filter -> filter > 4uy) then
                            Error "PNG uses an unknown row filter"
                        else
                            let pixels = Array.zeroCreate<byte> (width * height * 4)
                            let line = Array.zeroCreate<byte> rowBytes
                            let previous = Array.zeroCreate<byte> rowBytes

                            for y in 0 .. height - 1 do
                                let filter = filters[y]

                                for x in 0 .. rowBytes - 1 do
                                    let value = int raw[y * (rowBytes + 1) + 1 + x]
                                    let left = if x >= channels then int line[x - channels] else 0
                                    let up = int previous[x]

                                    let upLeft = if x >= channels then int previous[x - channels] else 0

                                    let restored = (value + predictor filter left up upLeft) &&& 0xFF

                                    line[x] <- byte restored

                                for x in 0 .. width - 1 do
                                    let source = x * channels
                                    let target = (y * width + x) * 4
                                    pixels[target] <- line[source]
                                    pixels[target + 1] <- line[source + 1]
                                    pixels[target + 2] <- line[source + 2]

                                    pixels[target + 3] <- if channels = 4 then line[source + 3] else 255uy

                                Array.blit line 0 previous 0 rowBytes

                            Ok {
                                Width = width
                                Height = height
                                Pixels = pixels
                            }
                with :? InvalidDataException as error ->
                    Error $"PNG data cannot be decompressed: {error.Message}"
