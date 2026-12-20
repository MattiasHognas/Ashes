// expect: 23530
// A lambda applied where it is written that wraps an owned call result in `Ok` normalizes its
// result as a let-bound function does (the unnamed error type reads as `Never`) and releases the
// call result behind it, so the byte buffer is not left behind once per call.

let appendWritableBytes image fileOffset (initialized: Maybe(Bytes)) regionSize =
    if regionSize == 0
    then image
    else
        match initialized with
            | None ->
                regionSize
                |> Ashes.Byte.allocate
                |> Ashes.Byte.append(image)
            | Some(dataBytes) ->
                let padded =
                    fileOffset - Ashes.Byte.length(image)
                    |> Ashes.Byte.allocate
                    |> Ashes.Byte.append(image)
                in
                    let withData = Ashes.Byte.append(padded)(dataBytes)
                    in
                        fileOffset + regionSize - Ashes.Byte.length(withData)
                        |> Ashes.Byte.allocate
                        |> Ashes.Byte.append(withData)

let initialized (k: Int) =
    match k with
        | 0 -> None
        | _ ->
            k
            |> Ashes.Byte.allocate
            |> Some

let link (k: Int) (rodata: Bytes) =
    (let padded =
        100 + k
        |> Ashes.Byte.allocate
        |> Ashes.Byte.append(Ashes.Byte.allocate(3))
    in
        rodata
        |> Ashes.Byte.append(padded)
        |> (given (image) ->
            64
            |> appendWritableBytes(image)(200 + k)(initialized(k))
            |> Ok))

let run (k: Int) =
    match 7
    |> Ashes.Byte.allocate
    |> link(k) with
        | Ok(b) -> Ashes.Byte.length(b)
        | Error(_) -> 0

let recursive loop (n: Int) (t: Int) =
    if n == 0
    then t
    else loop(n - 1)(t + run(n % 3))

0
|> loop(100)
|> Ashes.Text.fromInt
|> Ashes.IO.print
