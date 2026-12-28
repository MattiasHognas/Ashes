// expect: t900;t901:t902;z/z;t903;t904:t905/k0|z/t1/t1|t7/t6/t6|z/t7/t7|z/t10/t10#t7:t8;z;t9#z;t1:t2;t0;t7:t8;z;t9
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Zero

let tx i = "t" + Ashes.Text.fromInt(i)

let sr r =
    match r with
        | Name(s) -> s
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let mkr i =
    match i % 3 with
        | 0 ->
            i
            |> tx
            |> Name
        | 1 ->
            Two(tx(i))([tx(i + 1)])
        | _ -> Zero

let mk i =
    if i % 5 == 4
    then []
    else [mkr(i), mkr(i + 1), mkr(i + 2)]

let show v =
    v
    |> Ashes.Collection.List.map(sr)
    |> Ashes.Text.join(";")

let recursive loop i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        loop(i + 1)(n)(match mk(i) with
            | Two(s, js) :: _ -> [Name(s)]
            | h :: _ -> [h]
            | [] -> [])((match st with
            | Two(s, js) :: _ -> [Name(s)]
            | h :: _ -> [h]
            | [] -> [], given (j: Int) -> show(st)))

let walk n =
    loop(0)(n)(mk(900))((mk(902), given (j: Int) -> "k0"))

let step i (st: List(R)) =
    async(match mk(i) with
        | p :: _ -> p :: st
        | [] -> st)

// An operation that awaits one of its own, which leaves every function type out of counted data.
let recursive later i n (st: List(R)) =
    async(if i == n
    then st
    else
        match await step(i)(st) with
            | Ok(nx) ->
                match await later(i + 1)(n)(nx) with
                    | Ok(r) -> r
                    | Error(_) -> st
            | Error(_) -> st)

let waited n =
    match 7
    |> mk
    |> later(0)(n)
    |> Ashes.Task.run with
        | Ok(st) -> show(st)
        | Error(_) -> "error"

Ashes.IO.print(walk(0) + "|" + walk(3) + "|" + walk(8) + "|" + walk(9) + "|" + walk(12) + "#" + waited(0) + "#" + waited(3))
