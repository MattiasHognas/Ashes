// A loop that passes its tuple parameter on unchanged and answers either the parameter or a captured
// tuple: on the rounds that answer the captured one, the heads of the list in the parameter (text
// made at run time and literals) are released with its cells.
// expect: 0t0:1s1:x1,y,z72t2:3s3:x3,y,z214t4:5s5:x5,y,z35
let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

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
        go(i + 1)(n)(acc + show(run(i)((i, "s" + Ashes.Text.fromInt(i), ["x" + Ashes.Text.fromInt(i), "y", "z" + Ashes.Text.fromInt(i * 7)]))))

""
|> go(0)(6)
|> Ashes.IO.print
