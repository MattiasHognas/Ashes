// expect: 25 55 / 36 36 / 35 4 / 33 33 / 45 25
type Held =
    | Empty
    | Full(Int -> Int, Str)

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
            let shifted (n: Int) =
                let xs = build(n)([])
                in
                    given (x: Int) -> x + offset + Ashes.Collection.List.length(xs)
            in
                let recursive opened (n: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                    if n <= 0
                    then
                        match m with
                            | Some(f) -> (f, b)
                            | None -> (b, b)
                    else
                        opened(n - 1)(n
                        |> mk
                        |> Some)(b)
                in
                    let recursive cells (n: Int) (m: Held) (b: Int -> Int) =
                        if n <= 0
                        then
                            match m with
                                | Full(f, _) -> (f, b)
                                | Empty -> (b, b)
                        else
                            cells(n - 1)(n
                            |> Ashes.Text.fromInt
                            |> Full(shifted(n)))(b)
                    in
                        let recursive counters (n: Int) (m: Counter) (b: Int -> Int) =
                            if n <= 0
                            then (m.go, b, m.tag)
                            else counters(n - 1)(Counter(go = shifted(n), tag = m.tag + 1))(b)
                        in
                            let recursive named (n: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                                if n <= 0
                                then
                                    match m with
                                        | Some(f) -> (f, f)
                                        | None -> (b, b)
                                else
                                    let c = shifted(n)
                                    in named(n - 1)(Some(c))(b)
                            in
                                let recursive mixed (n: Int) (m: Maybe(Int -> Int)) (b: Int -> Int) =
                                    if n <= 0
                                    then
                                        match m with
                                            | Some(f) -> (f, b)
                                            | None -> (b, b)
                                    else
                                        mixed(n - 1)(match m with
                                            | Some(f) ->
                                                f(n) % 4
                                                |> mk
                                                |> Some
                                            | None ->
                                                n
                                                |> mk
                                                |> Some)(b)
                                in
                                    let sum p =
                                        match p with
                                            | (f, g) -> f(1) * 10 + g(1)
                                    in
                                        let sum3 p =
                                            match p with
                                                | (f, g, k) -> Ashes.Text.fromInt(f(1) * 10 + g(1)) + " " + Ashes.Text.fromInt(k)
                                        in
                                            let shared = mk(4)
                                            in
                                                let show (n: Int) = Ashes.Text.fromInt(n)
                                                in
                                                    show(shared
                                                    |> opened(5)(None)
                                                    |> sum) + " " + show(shared
                                                    |> opened(0)(None)
                                                    |> sum) + " / " + show(4
                                                    |> shifted
                                                    |> cells(5)(Empty)
                                                    |> sum) + " " + show(5
                                                    |> mk
                                                    |> cells(4)(Empty)
                                                    |> sum) + " / " + sum3(counters(4)(Counter(go = shared, tag = 0))(shared)) + " / " + show(shared
                                                    |> named(5)(None)
                                                    |> sum) + " " + show(shared
                                                    |> named(1)(None)
                                                    |> sum) + " / " + show(shared
                                                    |> mixed(5)(None)
                                                    |> sum) + " " + show(shared
                                                    |> mixed(1)(None)
                                                    |> sum))

1
|> sums
|> Ashes.IO.print
