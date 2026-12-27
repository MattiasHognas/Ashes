// expect: 0t01pk112t23pk334t45pk55
let recursive sum xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let show (v: (Int, Str, List(Int))) =
    match v with
        | (k, s, js) ->
            Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.fromInt(sum(js)(0))

let showPairs (v: (Int, Str, List((Str, Int)))) =
    match v with
        | (k, s, js) ->
            match js with
                | (a, b) :: _ -> Ashes.Text.fromInt(k) + s + a + Ashes.Text.fromInt(b)
                | [] -> Ashes.Text.fromInt(k) + s

let run i st =
    (let q = (i, "t" + Ashes.Text.fromInt(i), [])
    in
        let recursive inner j a =
            if j == 2
            then
                if i % 2 == 0
                then q
                else a
            else inner(j + 1)(a)
        in inner(0)(st))

let recursive go i n acc =
    if i == n
    then acc
    else
        go(i + 1)(n)(acc + showPairs(run(i)((i, "p", [("k" + Ashes.Text.fromInt(i), i), ("z", 2)]))))

""
|> go(0)(6)
|> Ashes.IO.print
