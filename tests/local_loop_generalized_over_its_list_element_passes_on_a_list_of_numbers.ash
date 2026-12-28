// expect: 0t0:01s1:1234567931092t2:03s3:1234567931114t4:05s5:123456793113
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
        go(i + 1)(n)(acc + show(run(i)((i, "s" + Ashes.Text.fromInt(i), [i, 4096, 123456789012]))))

""
|> go(0)(6)
|> Ashes.IO.print
