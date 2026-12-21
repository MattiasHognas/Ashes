// expect: 349618
let pad (image: Bytes) (regionSize: Int) =
    if regionSize == 0
    then image
    else
        "xyz"
        |> Ashes.Byte.fromText
        |> Ashes.Byte.append(image)

let finish (bssSize: Int) (image: Bytes) =
    bssSize
    |> pad(image)
    |> Ok

let link (code: Bytes) (rodata: Maybe(Bytes)) (bssSize: Int) =
    match rodata with
        | None -> Ok(code)
        | Some(unpatched) ->
            unpatched
            |> Ashes.Byte.append(code)
            |> (given (image) ->
                bssSize
                |> pad(image)
                |> Ok)

let linkNamed (code: Bytes) (rodata: Maybe(Bytes)) (bssSize: Int) =
    match rodata with
        | None -> Ok(code)
        | Some(unpatched) ->
            unpatched
            |> Ashes.Byte.append(code)
            |> finish(bssSize)

let recursive sumBytes (bytes: Bytes) (index: Int) (acc: Int) =
    if index >= Ashes.Byte.length(bytes)
    then acc
    else
        sumBytes(bytes)(index + 1)(acc + Ashes.Number.UInt.toInt(Ashes.Byte.get(bytes)(index)))

let recursive churn i acc =
    if i == 0
    then acc
    else churn(i - 1)(Ashes.Byte.fromText("c" + Ashes.Text.fromInt(i)) :: acc)

let total result =
    match result with
        | Ok(image) ->
            let junk = churn(1000)([])
            in sumBytes(image)(0)(0) + Ashes.Collection.List.length(junk)
        | Error(message) -> Ashes.Text.byteLength(message)

let recursive drive i acc =
    if i == 0
    then acc
    else
        let rodata =
            if i % 2 == 0
            then
                "ro"
                |> Ashes.Byte.fromText
                |> Some
            else None
        in
            let code = Ashes.Byte.fromText("code" + Ashes.Text.fromInt(i))
            in
                drive(i - 1)(acc + total(link(code)(rodata)(i % 3)) + total(linkNamed(code)(rodata)(i % 3)))

0
|> drive(100)
|> Ashes.IO.print
