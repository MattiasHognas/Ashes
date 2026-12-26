// expect: t6,t7|t6,t7|t4,t5|t4,t5|t0,t1|t0,t1|t0,t1|t0,t1|a|
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let recursive loop i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                match ls(i) with
                    | s :: js ->
                        if i % 2 == 0
                        then
                            let x = [s]
                            in
                                match x with
                                    | p :: _ -> p :: js
                                    | [] -> js
                        else st
                    | [] -> st
        in loop(i + 1)(n)(a)(st :: acc)

let recursive show ys =
    match ys with
        | [] -> ""
        | y :: rest -> Ashes.Text.join(",")(y) + "|" + show(rest)

[]
|> loop(0)(8)(["a"])
|> show
|> Ashes.IO.print
