// exit: 6
// expect: line x1 x2 x3 tail 3
// Buffered output is flushed by `Ashes.IO.exit` after the values the program still owned are
// released: the bytes written from the released strings are already in the buffer and print whole.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive join (items: List(Str)) (acc: Str) =
    match items with
        | [] -> acc
        | item :: rest -> join(rest)(acc + " " + item)

let report (n: Int) =
    (let items = build(n)([])
    in
        let line = join(items)("line")
        in
            let _ = Ashes.IO.writeBuffered(line)
            in
                let _ = Ashes.IO.writeBuffered(" tail " + Ashes.Text.fromInt(n))
                in Ashes.IO.exit(n + 3))

report(3)
