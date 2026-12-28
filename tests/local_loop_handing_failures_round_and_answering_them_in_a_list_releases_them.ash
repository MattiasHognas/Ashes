// expect: ,xn2.n3,xn2|,xn2,xn2|,xn2,xn2.n3,n4,xn2|3,xn2||3,xn2,xn2|,xn2  ,xn6.n7,xn6|,xn6,xn6|,xn6,xn6.n7,n8,xn6|3,xn6||3,xn6,xn6|,xn6
type Err =
    | Deep(List(Str), Str)
    | Dup(Str)

let tx i = "n" + Ashes.Text.fromInt(i)

let wrapOf (m: Int) =
    (let recursive build (i: Int) acc =
        if i <= 0
        then acc
        else build(i - 1)(tx(i + m) :: acc)
    in
        let failed i =
            if i % 3 == 0
            then
                i + m
                |> tx
                |> Dup
                |> Error
            else
                "x"
                |> Deep(build(i % 4)([]))
                |> Error
        in
            let size e =
                match e with
                    | Deep(xs, s) -> s + Ashes.Text.join(".")(xs)
                    | Dup(s) -> s
            in
                let recursive shown rs acc =
                    match rs with
                        | [] -> acc
                        | Ok(n) :: rest -> shown(rest)(acc + Ashes.Text.fromInt(n))
                        | Error(e) :: rest -> shown(rest)(acc + "," + size(e))
                in
                    let recursive older i last before =
                        if i == 0
                        then before :: last :: []
                        else
                            older(i - 1)(failed(i))(last)
                    in
                        let recursive same i last =
                            if i == 0
                            then [last, last]
                            else
                                same(i - 1)(if i % 2 == 0
                                then last
                                else failed(i))
                        in
                            let recursive held i last acc =
                                if i == 0
                                then last :: acc
                                else
                                    held(i - 1)(failed(i))(last :: acc)
                            in
                                let recursive tupled i st =
                                    if i == 0
                                    then [st]
                                    else
                                        match st with
                                            | (n, _) -> tupled(i - 1)((n + 1, failed(i)))
                                in
                                    let recursive never i last =
                                        if i == 0
                                        then []
                                        else
                                            i
                                            |> failed
                                            |> never(i - 1)
                                    in
                                        let first = failed(1)
                                        in
                                            let a =
                                                2
                                                |> failed
                                                |> older(4)(first)
                                            in
                                                let b = same(3)(first)
                                                in
                                                    let c = held(3)(first)([])
                                                    in
                                                        let d =
                                                            match tupled(3)((0, first)) with
                                                                | (n, r) :: _ -> Ashes.Text.fromInt(n) + shown([r])("")
                                                                | [] -> "none"
                                                        in
                                                            let e =
                                                                shown(never(3)(first))("")
                                                            in shown(a)("") + "|" + shown(b)("") + "|" + shown(c)("") + "|" + d + "|" + e + "|" + shown(Ok(3) :: older(1)(first)(first))("") + "|" + shown([first])(""))

Ashes.IO.print(wrapOf(1) + "  " + wrapOf(5))
