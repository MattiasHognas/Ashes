// expect: t1:t1|t2:t2|lit:a;lit:a|t2:x,c1,c2,t2,t3;t52:|t7:x,t6,t7;t7:x,t6,t7|t1...:c1,t1,t2;k:t1..;k:t1.;k:t1;t51:/t1...:c1,t1,t2;k:t1..;k:t1.;k:t1;t51:
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let ls i = churn(i % 3)([tx(i), tx(i + 1)])

let mk i = [(tx(i), ls(i)), (tx(i + 50), [])]

let sp p =
    match p with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let show v =
    v
    |> Ashes.Collection.List.map(sp)
    |> Ashes.Text.join(";")

let recursive first i n (st: List((Str, List(Str)))) =
    if i == n
    then st
    else
        first(i + 1)(n)(match st with
            | (s, js) :: _ -> [(s, [s])]
            | [] -> [])

let recursive parts i n (st: List((Str, List(Str)))) =
    if i == n
    then st
    else
        parts(i + 1)(n)(match i % 4 with
            | 0 -> [("lit", ["a"]), ("b", [])]
            | 1 ->
                match st with
                    | p :: _ -> [p, p]
                    | [] -> []
            | 2 ->
                match mk(i) with
                    | (s, js) :: t -> (s, "x" :: js) :: t
                    | [] -> []
            | _ ->
                match (mk(i), st) with
                    | ((a, _) :: _, (_, js) :: _) -> [(a, js), (a, js)]
                    | _ -> st)

let recursive both i n (st: List((Str, List(Str)))) (old: List((Str, List(Str)))) =
    if i == n
    then show(st) + "/" + show(old)
    else
        let next =
            match st with
                | (s, js) :: rest -> (s + ".", js) :: ("k", [s]) :: rest
                | [] -> mk(i)
        in
            if i % 2 == 0
            then both(i + 1)(n)(next)(next)
            else both(i + 1)(n)(next)(st)

let r1 =
    1
    |> mk
    |> first(0)(1)
    |> show

let r2 =
    2
    |> mk
    |> first(0)(4)
    |> show

let r3 =
    1
    |> mk
    |> parts(0)(2)
    |> show

let r4 =
    1
    |> mk
    |> parts(0)(3)
    |> show

let r5 =
    1
    |> mk
    |> parts(0)(8)
    |> show

let r6 =
    2
    |> mk
    |> both(0)(3)(mk(1))

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5 + "|" + r6)
