// exit: 4
// expect: 3000
// A function that still owns a list when it calls `Ashes.IO.exit` releases the list first; the
// exit code is the list's length modulo 7, computed before the release.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("y" + Ashes.Text.fromInt(n) :: acc)

let recursive len xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> len(rest)(acc + 1)

let finish (n: Int) =
    (let xs = build(n)([])
    in
        let count = len(xs)(0)
        in
            let _ =
                count
                |> Ashes.Text.fromInt
                |> Ashes.IO.print
            in
                if count > 5
                then Ashes.IO.exit(len(xs)(0) % 7)
                else count)

finish(3000)
