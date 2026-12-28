// expect: t900zz/t902zz/k0 t800 t700#t900zz/900zz/t900zz t800 t0,t700#t900zz/900zz/t900zz t800 t0,t700#t900zz/900zz/t900zz t800 t2,t0,t700#t24zz/19zz/t19zz t4 t24,t22,t20,t18,t16,t14,t12,t10,t8,t6,t4,t2,t0,t700#6397
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = Ashes.Byte.fromText(tx(i) + "zz")

let show v =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let recursive bytes i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        let a =
            match (mk(i), tx(i)) with
                | (x, _) -> st
        in
            bytes(i + 1)(n)(if i % 5 == 4
            then mk(i)
            else a)((Ashes.Byte.length(st) - 1
            |> Ashes.Byte.subView(st)(1)
            |> Ashes.Byte.fromText, given (j: Int) -> show(st)))

let recursive text i n st =
    if i == n
    then st
    else
        let a =
            match (tx(i), tx(i + 1)) with
                | (x, _) -> st
        in
            if i % 7 == 6
            then a
            else
                text(i + 1)(n)(if i % 5 == 4
                then tx(i)
                else a)

let recursive list i n st =
    if i == n
    then st
    else
        let a =
            match (tx(i), [tx(i + 1)]) with
                | (x, _) -> st
        in
            list(i + 1)(n)(if i % 2 == 0
            then tx(i) :: a
            else a)

let walk n =
    bytes(0)(n)(mk(900))((mk(902), given (j: Int) -> "k0")) + " " + text(0)(n)(tx(800)) + " " + Ashes.Text.join(",")(list(0)(n)([tx(700)]))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join("#")([walk(0), walk(1), walk(2), walk(3), walk(25)]) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
