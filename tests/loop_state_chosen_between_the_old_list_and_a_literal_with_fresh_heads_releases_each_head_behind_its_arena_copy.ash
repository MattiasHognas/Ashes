// expect: t7t26t6t24t4t24t4t3t1t1t20t0a/t77t266t66t244t44t244t44t33t11t11t200t00a0
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive texts i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let x = [tx(i)]
                in
                    let y = tx(i + 20) :: x
                    in
                        if i % 2 == 0
                        then y
                        else x
        in texts(i + 1)(n)(a)(st :: acc)

let recursive pairs i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let x = [(tx(i), i)]
                in
                    if i % 2 == 0
                    then (tx(i + 20), i) :: x
                    else x
        in pairs(i + 1)(n)(a)(st :: acc)

let pairText p =
    match p with
        | (s, k) -> s + Ashes.Text.fromInt(k)

let recursive show f ys =
    match ys with
        | [] -> ""
        | y :: rest ->
            Ashes.Text.join("")(Ashes.Collection.List.map(f)(y)) + show(f)(rest)

Ashes.IO.print(show(given (s) -> s)(texts(0)(8)(["a"])([])) + "/" + show(pairText)(pairs(0)(8)([("a", 0)])([])))
