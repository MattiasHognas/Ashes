// expect: 10 15 17 18 23 | 10 15 17 18 23 | 26
type Err =
    | Deep(List(Str), Str)
    | Dup(Str)

let wrapOf (m: Int) =
    (let recursive build (i: Int) acc =
        if i <= 0
        then acc
        else build(i - 1)("n" + Ashes.Text.fromInt(i + m - 1) :: acc)
    in
        let recursive join acc xs =
            match xs with
                | [] -> acc
                | x :: rest -> join(acc + x)(rest)
        in
            let failed i =
                if i % 3 == 0
                then Error(Dup("d" + Ashes.Text.fromInt(i + m - 1)))
                else
                    "x"
                    |> Deep(build(i % 4)([]))
                    |> Error
            in
                let recursive keep i acc =
                    if i == 0
                    then acc
                    else keep(i - 1)(failed(i) :: acc)
                in
                    let size e =
                        match e with
                            | Deep(xs, s) ->
                                xs
                                |> join(s)
                                |> Ashes.Text.length
                            | Dup(s) -> Ashes.Text.length(s)
                    in
                        let recursive numbers rs acc =
                            match rs with
                                | [] -> acc
                                | Ok(n) :: rest -> numbers(rest)(acc + n)
                                | Error(e) :: rest -> numbers(rest)(acc + size(e))
                        in
                            let recursive older i last before =
                                if i == 0
                                then before :: last :: []
                                else
                                    older(i - 1)(failed(i))(last)
                            in
                                let count n =
                                    0
                                    |> numbers(Ok(7) :: keep(n)([]))
                                    |> Ashes.Text.fromInt
                                in
                                    let line u = count(1) + " " + count(2) + " " + count(3) + " " + count(4) + " " + count(6)
                                    in
                                        line(Unit) + " | " + line(Unit) + " | " + Ashes.Text.fromInt(numbers(Ok(18) :: older(4)(failed(1))(failed(2)))(0)))

1
|> wrapOf
|> Ashes.IO.print
