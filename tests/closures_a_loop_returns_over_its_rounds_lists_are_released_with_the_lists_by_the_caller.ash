// expect: 123100123100123100z100 72 123100123456100
// A loop whose state is a closure a call answered around a function literal reads a list each round made.
// The caller gets the lists the last rounds left with the closure, and gives them back: with many
// such closures in a list, where some rounds hand their closure on unchanged, and where each
// round's closure calls the one before it.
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
                            if i % 3 == 0
                            then last(i - 1)(size)(a)
                            else
                                (given (u: Unit) -> joined("")(xs))
                                |> wrapped
                                |> last(i - 1)(size)
                in
                    let recursive nested (i: Int) (size: Int) (a: Unit -> Str) =
                        if i <= 0
                        then a
                        else
                            let xs = build(size)([])
                            in
                                (given (u: Unit) ->
                                    joined(if i == 1
                                    then a(Unit)
                                    else "")(xs))
                                |> wrapped
                                |> nested(i - 1)(size + 3)
                    in
                        let recursive many (k: Int) acc =
                            if k < 0
                            then acc
                            else
                                many(k - 1)(last(k)(3)(wrapped(given (u: Unit) -> "z")) :: acc)
                        in
                            let recursive all fs acc =
                                match fs with
                                    | [] -> acc
                                    | f :: rest -> all(rest)(f(Unit) + acc)
                            in
                                let recursive sum (k: Int) (acc: Int) =
                                    if k == 0
                                    then acc
                                    else
                                        sum(k - 1)(acc + Ashes.Text.byteLength(last(1)(k)(given (u: Unit) -> "z")(Unit)))
                                in
                                    all(many(3)([]))("") + " " + Ashes.Text.fromInt(sum(9)(0)) + " " + nested(2)(3)(given (u: Unit) -> "z")(Unit))

100
|> program
|> Ashes.IO.print
