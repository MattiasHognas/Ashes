// expect: used!|t1:t1,t1,t1,t1,t2|t1:t1,t2|t1:t1,t1,t1,t1,t2|t1:t1,t2|t3:t3,t4|t3:t3,t4/t3:t3,t3,t4/t3:t3,t4|t3:t3,t4/t0:t0,t1/t0:t0,t1|t1:t1,t2/t1:t1,t2/t1:t1,t2
// One text matched out of a loop's state is stored in the next tuple and heads its list, whose tail is
// the matched list or a part of it, for a state the loop counts and for one it keeps in the arena.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let used =
    match storedThunks with
        | t :: _ -> t(Unit)
        | [] -> "none"

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive whole i n st =
    if i == n
    then st
    else
        whole(i + 1)(n)(match st with
            | (s, js) -> (s, s :: js))

let recursive rest i n st =
    if i == n
    then st
    else
        rest(i + 1)(n)(match st with
            | (s, js) ->
                (s, s :: (match js with
                    | _ :: t -> t
                    | [] -> [])))

let recursive wholeLet i n st =
    if i == n
    then st
    else
        let next =
            match st with
                | (s, js) -> (s, s :: js)
        in wholeLet(i + 1)(n)(next)

let recursive restLet i n st =
    if i == n
    then st
    else
        let next =
            match st with
                | (s, js) ->
                    (s, s :: (match js with
                        | _ :: t -> t
                        | [] -> []))
        in restLet(i + 1)(n)(next)

let recursive fresh i n st =
    if i == n
    then st
    else
        fresh(i + 1)(n)(match mk(i) with
            | (s, js) ->
                (s, s :: (match js with
                    | _ :: t -> t
                    | [] -> [])))

let finish st k =
    match k with
        | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)

let first =
    (mk(2), given (j: Int) -> "k")

let recursive nested i n st k =
    if i == n
    then finish(st)(k)
    else
        let part =
            match st with
                | (s, js) ->
                    if i % 2 == 0
                    then (s, s :: js)
                    else
                        (s, s :: (match js with
                            | _ :: t -> t
                            | [] -> []))
        in
            nested(i + 1)(n)(if i % 3 == 0
            then mk(i)
            else st)((part, given (j: Int) -> show(st)))

let recursive nestedLet i n st k =
    if i == n
    then finish(st)(k)
    else
        let next =
            match st with
                | (s, js) ->
                    ((s, s :: (match js with
                        | _ :: t -> t
                        | [] -> [])), given (j: Int) -> show(st))
        in nestedLet(i + 1)(n)(st)(next)

let shown =
    [1
    |> mk
    |> whole(0)(3), 1
    |> mk
    |> rest(0)(4), 1
    |> mk
    |> wholeLet(0)(3), 1
    |> mk
    |> restLet(0)(4), 1
    |> mk
    |> fresh(0)(4)]
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

[used, shown, nested(0)(5)(mk(1))(first), nested(0)(4)(mk(1))(first), nestedLet(0)(3)(mk(1))(first)]
|> Ashes.Text.join("|")
|> Ashes.IO.print
