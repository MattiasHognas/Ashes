// expect: 22800 39300
// Functions that take a captured list apart and build it again, captured by closures both directly
// and through each other. A closure's copy holds one copy of each function, shared by all that
// captured it, so the list in it must be rebuilt beside the old one, never in its place.
let recursive build (i: Int) (acc: List(Str)) =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let recursive mark (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest -> x + "!" :: mark(rest)

let recursive size (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> size(rest)(acc + Ashes.Text.byteLength(x))

let recursive flip (xs: List(Str)) (acc: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> flip(rest)(x :: acc)

let run (seed: Int) =
    (let words = build(seed)([])
    in
        let first (x: Int) =
            size(mark(words))(x)
        in
            let turned (x: Int) =
                match words with
                    | [] -> x
                    | w :: rest ->
                        x
                        |> first
                        |> size(flip(w + "?" :: rest)([]))
            in
                let both (x: Int) = turned(x) + first(x)
                in
                    let last (x: Int) = both(x) + turned(x) + first(x)
                    in
                        let recursive keep (i: Int) (acc: List(Int -> Int)) =
                            if i <= 0
                            then acc
                            else
                                keep(i - 1)((given (x: Int) -> last(x) + both(x) + first(x) + i) :: acc)
                        in
                            let recursive total (fs: List(Int -> Int)) (acc: Int) =
                                match fs with
                                    | [] -> acc
                                    | f :: rest -> total(rest)(acc + f(1) + f(2))
                            in
                                total(keep(50)([]))(0))

Ashes.IO.print(Ashes.Text.fromInt(run(7)) + " " + Ashes.Text.fromInt(run(12)))
