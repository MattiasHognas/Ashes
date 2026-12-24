// expect: 55 25 / 55 35 / 75 25 / 55 25 / 25 55 / 55 35
type Counter =
    | go: Int -> Int
    | tag: Int

let sums (offset: Int) =
    (let recursive build (i: Int) acc =
        if i <= 0
        then acc
        else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)
    in
        let mk (n: Int) =
            let xs = build(n)([])
            in
                given (x: Int) -> x + Ashes.Collection.List.length(xs)
        in
            let plain (n: Int) =
                given (x: Int) -> x + n + offset
            in
                let kept = mk(6)
                in
                    let ends (m: Maybe(Int -> Int)) (b: Int -> Int) =
                        match m with
                            | Some(f) -> (f, b)
                            | None -> (b, b)
                    in
                        let recursive made (n: Int) (at: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                            if n <= 0
                            then ends(m)(b)
                            else
                                made(n - 1)(at)(Some(if n == at
                                then b
                                else mk(n)))(b)
                        in
                            let recursive written (n: Int) (at: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                                if n <= 0
                                then ends(m)(b)
                                else
                                    written(n - 1)(at)(Some(if n == at
                                    then b
                                    else
                                        given (x: Int) -> x + n + offset))(b)
                            in
                                let recursive outer (n: Int) (at: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                                    if n <= 0
                                    then ends(m)(b)
                                    else
                                        outer(n - 1)(at)(Some(if n == at
                                        then kept
                                        else mk(n)))(b)
                                in
                                    let recursive named (n: Int) (at: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                                        if n <= 0
                                        then ends(m)(b)
                                        else
                                            named(n - 1)(at)(Some(if n == at
                                            then b
                                            else
                                                let c = mk(n)
                                                in c))(b)
                                    in
                                        let recursive counters (n: Int) (at: Int) (m: Counter) (b: Int -> Int) =
                                            if n <= 0
                                            then (m.go, b)
                                            else
                                                counters(n - 1)(at)(Counter(go = match n with
                                                    | 1 -> mk(n)
                                                    | _ -> b, tag = n))(b)
                                        in
                                            let recursive pairs (n: Int) (at: Int) (m: Maybe((Int -> Int, Int))) (b: Int -> Int) =
                                                if n <= 0
                                                then
                                                    match m with
                                                        | Some((f, _)) -> (f, b)
                                                        | None -> (b, b)
                                                else
                                                    pairs(n - 1)(at)(Some((if n == at
                                                    then b
                                                    else plain(n), n)))(b)
                                            in
                                                let sum p =
                                                    match p with
                                                        | (f, g) -> f(1) * 10 + g(1)
                                                in
                                                    let shared = mk(4)
                                                    in
                                                        let show (n: Int) = Ashes.Text.fromInt(n)
                                                        in
                                                            show(shared
                                                            |> made(4)(1)(None)
                                                            |> sum) + " " + show(shared
                                                            |> made(4)(2)(None)
                                                            |> sum) + " / " + show(shared
                                                            |> written(4)(1)(None)
                                                            |> sum) + " " + show(shared
                                                            |> written(4)(3)(None)
                                                            |> sum) + " / " + show(shared
                                                            |> outer(4)(1)(None)
                                                            |> sum) + " " + show(shared
                                                            |> outer(4)(2)(None)
                                                            |> sum) + " / " + show(shared
                                                            |> named(4)(1)(None)
                                                            |> sum) + " " + show(shared
                                                            |> named(4)(2)(None)
                                                            |> sum) + " / " + show(shared
                                                            |> counters(4)(1)(Counter(go = shared, tag = 0))
                                                            |> sum) + " " + show(shared
                                                            |> counters(0)(1)(Counter(go = shared, tag = 0))
                                                            |> sum) + " / " + show(shared
                                                            |> pairs(4)(1)(None)
                                                            |> sum) + " " + show(shared
                                                            |> pairs(4)(2)(None)
                                                            |> sum))

1
|> sums
|> Ashes.IO.print
