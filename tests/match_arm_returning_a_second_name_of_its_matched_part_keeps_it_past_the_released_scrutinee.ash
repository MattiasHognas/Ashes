// expect: t9 t8 q t6 t5 t4 q t2 t1 |t9 t8 q t6 t5 t4 q t2 t1 |t109 t108 q t106 t105 t104 q t102 t101 |t9+t109 t8+t108 q t6+t106 t5+t105 t4+t104 q t2+t102 t1+t101 |t9+t10 t8+t9 q t6+t7 t5+t6 t4+t5 q t2+t3 t1+t2 |t9 t8 q t6 t5 t4 q t2 t1 |
// A match arm gives its matched part a second name and returns that name, while the other arm
// returns the parameter: `| x :: _ -> let a = x in a`. The matched list is the call's own result,
// released when the arm ends, so the arm must take a reference to the part for its result exactly
// as it does for `x` itself. Covered: one alias and an alias of an alias of the head, an alias of
// the tail, an alias of the whole list named by an as-pattern, a head that is itself a list, and
// an alias whose target name a later let binds again.
let tx i = "t" + Ashes.Text.fromInt(i)

let mks (i: Int) =
    if i % 4 == 3
    then []
    else [tx(i), tx(i + 100)]

let mkl (i: Int) =
    if i % 4 == 3
    then []
    else [[tx(i), tx(i + 1)], [tx(i + 100)]]

let once (i: Int) (st: Str) =
    match mks(i) with
        | x :: _ ->
            let a = x
            in a
        | [] -> st

let twice (i: Int) (st: Str) =
    match mks(i) with
        | x :: _ ->
            let a = x
            in
                let b = a
                in b
        | [] -> st

let rest (i: Int) (st: List(Str)) =
    match mks(i) with
        | _ :: js ->
            let k = js
            in k
        | [] -> st

let whole (i: Int) (st: List(Str)) =
    match mks(i) with
        | _ :: _ as all ->
            let a = all
            in a
        | [] -> st

let inner (i: Int) (st: List(Str)) =
    match mkl(i) with
        | l :: _ ->
            let a = l
            in
                let b = a
                in b
        | [] -> st

let rebound (i: Int) (st: Str) =
    match mks(i) with
        | x :: _ ->
            let a = x
            in
                let x = st
                in a
        | [] -> st

let recursive texts (step: Int -> Str -> Str) (i: Int) (acc: Str) =
    if i == 0
    then acc
    else texts(step)(i - 1)(acc + step(i)("q") + " ")

let recursive lists (step: Int -> List(Str) -> List(Str)) (i: Int) (acc: Str) =
    if i == 0
    then acc
    else
        lists(step)(i - 1)(acc + Ashes.Text.join("+")(step(i)(["q"])) + " ")

Ashes.IO.print(texts(once)(9)("") + "|" + texts(twice)(9)("") + "|" + lists(rest)(9)("") + "|" + lists(whole)(9)("") + "|" + lists(inner)(9)("") + "|" + texts(rebound)(9)("") + "|")
