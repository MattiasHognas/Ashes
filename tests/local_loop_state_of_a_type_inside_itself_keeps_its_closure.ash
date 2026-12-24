// expect: 25 55 / 35 55 / 7 4 / b1b2b3 b1b2b3
type Box(a) =
    | Box(a, Int)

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
                let recursive opened (n: Int) (m: Maybe(Maybe(Int -> Int))) (b: Int -> Int) =
                    if n <= 0
                    then
                        match m with
                            | Some(Some(f)) -> (f, b)
                            | _ -> (b, b)
                    else
                        opened(n - 1)(n
                        |> mk
                        |> Some
                        |> Some)(b)
                in
                    let recursive boxed (n: Int) (m: Box(Box(Int -> Int))) (b: Int -> Int) =
                        if n <= 0
                        then
                            match m with
                                | Box(Box(f, _), k) ->
                                    (f, given (x: Int) -> b(x) + k)
                        else
                            boxed(n - 1)(Box(Box(shifted(n))(n))(n - 1))(b)
                    in
                        let recursive counted (n: Int) (m: Maybe(Maybe(List(Int -> Int)))) =
                            if n <= 0
                            then
                                match m with
                                    | Some(Some(f :: g :: _)) -> f(1) + g(2)
                                    | _ -> 4
                            else counted(n - 1)(Some(Some([mk(n), shifted(n + 1)])))
                        in
                            let recursive texts (n: Int) (m: Maybe(Maybe(List(Str)))) =
                                if n <= 0
                                then
                                    match m with
                                        | Some(Some(xs)) -> Ashes.Text.join("")(xs)
                                        | _ -> "none"
                                else
                                    []
                                    |> build(4 - n)
                                    |> Some
                                    |> Some
                                    |> texts(n - 1)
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
                                            |> opened(5)(None)
                                            |> sum) + " " + show(shared
                                            |> opened(0)(None)
                                            |> sum) + " / " + show(shared
                                            |> boxed(4)(Box(Box(shared)(0))(0))
                                            |> sum) + " " + show(shared
                                            |> boxed(0)(Box(Box(shared)(0))(0))
                                            |> sum) + " / " + show(counted(3)(None)) + " " + show(counted(0)(None)) + " / " + texts(2)(None) + " " + texts(1)(None))

1
|> sums
|> Ashes.IO.print
