// expect-compile-error: ASH006
let last file =
    (let closed = Ashes.IO.File.close(file)
    in
        match Ashes.IO.File.readLine(file) with
            | Some(text) -> text
            | None -> "none")

match Ashes.IO.File.open("/etc/hostname") with
    | Ok(file) ->
        file
        |> last
        |> Ashes.IO.print
    | Error(m) -> Ashes.IO.print(m)
