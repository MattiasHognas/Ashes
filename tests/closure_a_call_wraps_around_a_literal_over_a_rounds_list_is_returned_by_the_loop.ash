// expect: 121 z 123456789101 192
// A loop hands on the closure a call answers around a function literal, which reads a list the
// round made and a local function with a trait requirement. The closure the loop returns still
// reads the last round's list after further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let program (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive joined acc xs =
            match xs with
                | [] ->
                    if pad == ""
                    then acc + acc
                    else acc
                | x :: rest -> joined(acc + x)(rest)
        in
            let wrapped (f: Unit -> Str) =
                given (u: Unit) -> f(u) + pad
            in
                let recursive last (i: Int) (size: Int) (a: Unit -> Str) =
                    if i <= 0
                    then a
                    else
                        let xs = build(size)([])
                        in
                            (given (u: Unit) -> joined("")(xs))
                            |> wrapped
                            |> last(i - 1)(size)
                in
                    let kept =
                        last(4)(2)(given (u: Unit) -> "z")
                    in
                        let none =
                            last(0)(2)(given (u: Unit) -> "z")
                        in
                            let longer =
                                last(1)(10)(given (u: Unit) -> "z")
                            in
                                let junk = build(100)([])
                                in
                                    kept(Unit) + " " + none(Unit) + " " + longer(Unit) + " " + Ashes.Text.fromInt(junk
                                    |> joined("")
                                    |> Ashes.Text.byteLength))

1
|> program
|> Ashes.IO.print
