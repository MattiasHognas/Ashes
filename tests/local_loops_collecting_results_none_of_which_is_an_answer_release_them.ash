// expect: 125|none1w2w3none0none1w2w3none0none190|w1w2none3none0w1w2none3none0w1 180000 56 5656 32-32324-241
// Loops inside a function collect what another loop answers there: errors holding a matched list, and
// no `Ok` in any round. The collected list is read at two types of the `Ok` side, at one, and once
// more behind its loop; beside them a loop collects closures with an open part. Every counted answer
// is released with the list.
type E =
    | Deep(List(Str), Str)
    | Dup(Str)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("n" + Ashes.Text.fromInt(i) :: acc)

let recursive len xs n =
    match xs with
        | [] -> n
        | _ :: r -> len(r)(n + 1)

let wrapOf (n: Int) =
    (let lists = [build(n)([]), build(2)([])]
    in
        let recursive find xss want =
            match xss with
                | [] -> Error(Dup("none" + Ashes.Text.fromInt(want)))
                | xs :: rest ->
                    if len(xs)(0) == want
                    then
                        "w"
                        |> Deep(xs)
                        |> Error
                    else find(rest)(want)
        in
            let recursive keep i acc =
                if i == 0
                then acc
                else keep(i - 1)(find(lists)(i % 4) :: acc)
            in
                let kept = keep(9)([])
                in
                    let recursive ints rs t =
                        match rs with
                            | [] -> t
                            | Ok(k) :: r -> ints(r)(t + k)
                            | Error(Deep(xs, s)) :: r -> ints(r)(t + len(xs)(0) * 10)
                            | Error(Dup(s)) :: r -> ints(r)(t + Ashes.Text.length(s))
                    in
                        let recursive strs rs t =
                            match rs with
                                | [] -> t
                                | Ok(k) :: r -> strs(r)(t + k)
                                | Error(Deep(xs, s)) :: r ->
                                    strs(r)(t + s + Ashes.Text.fromInt(len(xs)(0)))
                                | Error(Dup(s)) :: r -> strs(r)(t + s)
                        in
                            Ashes.Text.fromInt(ints(kept)(0)) + strs(kept)("|"))

let deep (rounds: Int) =
    (let lists = [build(3)([]), build(1)([]), build(2)([])]
    in
        let recursive find xss want =
            match xss with
                | [] -> Error(Dup("none"))
                | xs :: rest ->
                    if len(xs)(0) == want
                    then
                        "w"
                        |> Deep(xs)
                        |> Error
                    else find(rest)(want)
        in
            let recursive keep i acc =
                if i == 0
                then acc
                else keep(i - 1)(find(lists)(i % 5) :: acc)
            in
                let show r =
                    match r with
                        | Error(Deep(xs, s)) ->
                            Ashes.Text.fromInt(len(xs)(0)) + s
                        | Error(Dup(s)) -> s
                        | Ok(k) -> Ashes.Text.fromInt(k)
                in
                    let recursive total rs sum =
                        match rs with
                            | [] -> sum
                            | r :: rest ->
                                total(rest)(sum + Ashes.Text.length(show(r)))
                    in
                        let kept = keep(20)([])
                        in
                            let line u =
                                0
                                |> total(kept)
                                |> Ashes.Text.fromInt
                            in
                                Ashes.Text.fromInt(total(keep(rounds)([]))(0) / 14 * 45) + " " + Ashes.Text.fromInt(total(keep(20)([]))(0)) + " " + line(Unit) + line(Unit))

let closures (n: Int) =
    (let names = build(n)([])
    in
        let recursive rev xs acc =
            match xs with
                | [] -> acc
                | x :: r -> rev(r)(x :: acc)
        in
            let recursive fns i acc =
                if i == 0
                then acc
                else
                    fns(i - 1)((i, given (u: Int) -> len(names)(u + i), None) :: acc)
            in
                let recursive run fs t =
                    match fs with
                        | [] -> t
                        | (i, f, None) :: r -> run(r)(t + f(i))
                        | (i, f, Some(_)) :: r -> run(r)(t)
                in
                    let fs = fns(4)([])
                    in
                        Ashes.Text.fromInt(run(rev(fs)([]))(0)) + "-" + Ashes.Text.fromInt(run(fs)(0)) + Ashes.Text.fromInt(len(rev(names)([]))(0)))

Ashes.IO.print(wrapOf(3) + wrapOf(1) + " " + deep(20000) + " " + closures(3) + closures(1))
