// expect: 000005
let name prefix i = prefix + Ashes.Text.fromInt(i)

let score r =
    match r with
        | Ok(_) -> 1
        | Error(_) -> 0

let present r =
    match r with
        | Ok(true) -> 1
        | Ok(false) -> 0
        | Error(_) -> 0

let recursive go i acc =
    if i == 5
    then acc
    else
        let written =
            i
            |> name("body-")
            |> Ashes.IO.File.writeText(name("host-arg-")(i))
            |> score
        in
            let read =
                i
                |> name("host-arg-")
                |> Ashes.IO.File.readText
                |> score
            in
                let bytes =
                    i
                    |> name("host-arg-")
                    |> Ashes.IO.File.readAllBytes
                    |> score
                in
                    let found =
                        i
                        |> name("host-arg-")
                        |> Ashes.IO.File.exists
                        |> present
                    in
                        let moved =
                            i
                            |> name("host-moved-")
                            |> Ashes.IO.File.replace(name("host-arg-")(i))
                            |> score
                        in
                            let made =
                                i
                                |> name("host-dir-")
                                |> Ashes.IO.Directory.createAll
                                |> score
                            in
                                let listed =
                                    i
                                    |> name("host-dir-")
                                    |> Ashes.IO.Directory.entries
                                    |> score
                                in
                                    let removed =
                                        i
                                        |> name("host-dir-")
                                        |> Ashes.IO.Directory.removeTree
                                        |> score
                                    in
                                        let env =
                                            i
                                            |> name("ASHES_HOST_ARG_")
                                            |> Ashes.IO.Environment.get
                                            |> score
                                        in
                                            let _ =
                                                i * 0
                                                |> Ashes.Text.fromInt
                                                |> Ashes.IO.writeBuffered
                                            in go(i + 1)(acc + written * read * bytes * found * moved * made * listed * removed * env)

let total = go(0)(0)

let _ = Ashes.IO.flush(Unit)

total
|> Ashes.Text.fromInt
|> Ashes.IO.print
