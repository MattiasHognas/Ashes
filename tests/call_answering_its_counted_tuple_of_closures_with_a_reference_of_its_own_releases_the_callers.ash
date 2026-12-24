// expect: 65 65 98 65 65 65 | 65 65 65 65 65 56 | 65 65 65 65 65 36
// A loop answers a pair of closures, and a function written inside another one, reading that one's
// number, is handed the pair: it answers the pair on both branches, the pair or a new one, the pair
// or its two parts turned round, the pair out of a match on a text, or what a second such function
// answers. Each answer holds a reference of its own to the pair, so the caller's own one is released
// beside it. Nothing is live at the end.
let wrapper (seed: Int) =
    (let recursive names (i: Int) acc =
        if i <= 0
        then acc
        else names(i - 1)("name" + Ashes.Text.fromInt(i) :: acc)
    in
        let counter (n: Int) =
            let ns = names(n)([])
            in
                given (x: Int) -> x + Ashes.Collection.List.length(ns)
        in
            let recursive turned (n: Int) (a: Int -> Int) (b: Int -> Int) =
                if n == 0
                then (a, b)
                else
                    if n == 1
                    then (b, a)
                    else
                        turned(n - 2)(counter(n))(a)
            in
                let total p =
                    match p with
                        | (f, g) -> f(1) * 10 + g(1)
                in
                    let run (n: Int) =
                        let plain x =
                            if n > 50
                            then x
                            else x
                        in
                            let fresh x =
                                if n > 50
                                then (counter(1), counter(n))
                                else x
                            in
                                let other x =
                                    if n == 1
                                    then (counter(8), counter(n + 6))
                                    else x
                                in
                                    let swapped x =
                                        match x with
                                            | (f, g) ->
                                                if n > 50
                                                then (g, f)
                                                else x
                                    in
                                        let read x =
                                            match Ashes.Text.fromInt(n) with
                                                | "77" -> x
                                                | _ -> x
                                        in
                                            let again x =
                                                let r = fresh(x)
                                                in
                                                    if n > 40
                                                    then x
                                                    else r
                                            in
                                                let shared = counter(4)
                                                in
                                                    let show v =
                                                        v
                                                        |> total
                                                        |> Ashes.Text.fromInt
                                                    in
                                                        show(shared
                                                        |> turned(0)(counter(5))
                                                        |> plain) + " " + show(shared
                                                        |> turned(0)(counter(5))
                                                        |> fresh) + " " + show(shared
                                                        |> turned(0)(counter(5))
                                                        |> other) + " " + show(shared
                                                        |> turned(0)(counter(5))
                                                        |> swapped) + " " + show(shared
                                                        |> turned(0)(counter(5))
                                                        |> read) + " " + show(shared
                                                        |> turned(n - 1)(counter(5))
                                                        |> again)
                    in run(seed) + " | " + run(seed + 1) + " | " + run(seed + 2))

1
|> wrapper
|> Ashes.IO.print
