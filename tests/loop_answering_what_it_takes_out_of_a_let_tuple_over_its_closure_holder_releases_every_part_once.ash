// expect: boxed t900/t901|t900/t901!0#t0/t1|t0/t1!1#t1|t12#t2/t3|t2/t3!3#t39|t3940#300 boxrec t900/t901!0#t0/t1!1#t12#t2/t3!3#t3940#300 ctor t900/t901#t0/t1#t1#t2/t3#t39#300 ctorp t900/t901!#t0/t1!#t1#t2/t3!#t39#300 fun t900/t901!t900/t901#t0/t1!t0/t1#t1t1#t2/t3!t2/t3#t39t39#300 iff t900/t901!#t0/t1#t1#t2/t3#t39#300 inner t900/t901!#t0/t1#t1#t2/t3!#t39#300 lone t900/t901!|t900/t901#t0/t1!|t0/t1#t1|t1#t2/t3!|t2/t3#t39|t39#300 lst2 t900/t901|t900#t0/t1|t0##t2/t3|t2#t39|t39/t39#300 lst t900/t901#t0/t1##t2/t3#t39#300 mat t900/t901#t0/t1!#t1/t1#t2/t3#t39#300 nested 0t900/t901t900z#1t0/t1t0z#2t1t1/t1z#3t2/t3t2z#40t39t39/t39z#300 part t900/t901!#t0/t1!#t1#t2/t3!#t39#300 partq t900#t0#t1/t1#t2#t39/t39#300 self t900/t901#t0/t1#t1#t2/t3#t39#300
// A loop answers, at its exit, something it takes out of a tuple a let built over its state, a variant
// holding a closure: new closures over the held one are among the parts.
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let cl s =
    given (u: Unit) -> s

type Bx(a) =
    | Bx(a, Int)

type Hd(a) =
    | held: a
    | num: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 2 == 0
    then
        i + 1
        |> tx
        |> cl
        |> Fn(tx(i))
    else
        i
        |> tx
        |> Plain

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive loop_boxed i n st =
    if i == n
    then
        let w =
            (Bx([st, match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o])(i), st)
        in
            match w with
                | (a, b) -> a
    else
        loop_boxed(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_boxed n =
    900
    |> mk
    |> loop_boxed(0)(n)

let showRes_boxed v =
    match v with
        | Bx(q, k) ->
            Ashes.Text.join("|")(Ashes.Collection.List.map(show)(q)) + Ashes.Text.fromInt(k)

let kept_boxed = [walk_boxed(0), walk_boxed(1), walk_boxed(2), walk_boxed(3), walk_boxed(40)]

let noise_boxed =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_boxed =
    "boxed " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_boxed)(kept_boxed)) + "#" + Ashes.Text.fromInt(noise_boxed)

let recursive loop_boxrec i n st =
    if i == n
    then
        let w =
            (Hd(held = match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o, num = i), st)
        in
            match w with
                | (a, b) -> a
    else
        loop_boxrec(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_boxrec n =
    900
    |> mk
    |> loop_boxrec(0)(n)

let showRes_boxrec v = show(v.held) + Ashes.Text.fromInt(v.num)

let kept_boxrec = [walk_boxrec(0), walk_boxrec(1), walk_boxrec(2), walk_boxrec(3), walk_boxrec(40)]

let noise_boxrec =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_boxrec =
    "boxrec " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_boxrec)(kept_boxrec)) + "#" + Ashes.Text.fromInt(noise_boxrec)

let recursive loop_ctor i n st =
    if i == n
    then
        let w = (Some(st), i)
        in
            match w with
                | (a, b) -> a
    else
        loop_ctor(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_ctor n =
    900
    |> mk
    |> loop_ctor(0)(n)

let showRes_ctor v =
    match v with
        | Some(q) -> show(q)
        | None -> "none"

let kept_ctor = [walk_ctor(0), walk_ctor(1), walk_ctor(2), walk_ctor(3), walk_ctor(40)]

let noise_ctor =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_ctor =
    "ctor " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_ctor)(kept_ctor)) + "#" + Ashes.Text.fromInt(noise_ctor)

let recursive loop_ctorp i n st =
    if i == n
    then
        let w =
            (Some(match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o), i)
        in
            match w with
                | (a, b) -> a
    else
        loop_ctorp(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_ctorp n =
    900
    |> mk
    |> loop_ctorp(0)(n)

let showRes_ctorp v =
    match v with
        | Some(q) -> show(q)
        | None -> "none"

let kept_ctorp = [walk_ctorp(0), walk_ctorp(1), walk_ctorp(2), walk_ctorp(3), walk_ctorp(40)]

let noise_ctorp =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_ctorp =
    "ctorp " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_ctorp)(kept_ctorp)) + "#" + Ashes.Text.fromInt(noise_ctorp)

let recursive loop_fun i n st =
    if i == n
    then
        let w =
            (given (u: Unit) ->
                show(match st with
                    | Fn(s, f) ->
                        Fn(s)(given (u: Unit) -> f(Unit) + "!")
                    | o -> o) + show(st), i)
        in
            match w with
                | (f, b) -> f
    else
        loop_fun(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_fun n =
    900
    |> mk
    |> loop_fun(0)(n)

let showRes_fun v = v(Unit)

let kept_fun = [walk_fun(0), walk_fun(1), walk_fun(2), walk_fun(3), walk_fun(40)]

let noise_fun =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_fun =
    "fun " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_fun)(kept_fun)) + "#" + Ashes.Text.fromInt(noise_fun)

let recursive loop_iff i n st =
    if i == n
    then
        let w =
            (if i % 2 == 0
            then
                match st with
                    | Fn(s, f) ->
                        Fn(s)(given (u: Unit) -> f(Unit) + "!")
                    | o -> o
            else st, i)
        in
            match w with
                | (a, b) -> a
    else
        loop_iff(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_iff n =
    900
    |> mk
    |> loop_iff(0)(n)

let showRes_iff v = show(v)

let kept_iff = [walk_iff(0), walk_iff(1), walk_iff(2), walk_iff(3), walk_iff(40)]

let noise_iff =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_iff =
    "iff " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_iff)(kept_iff)) + "#" + Ashes.Text.fromInt(noise_iff)

let recursive loop_inner i n st =
    if i == n
    then
        let w =
            ((i, match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o), st)
        in
            match w with
                | ((k, a), b) ->
                    if k == 1
                    then b
                    else a
    else
        loop_inner(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_inner n =
    900
    |> mk
    |> loop_inner(0)(n)

let showRes_inner v = show(v)

let kept_inner = [walk_inner(0), walk_inner(1), walk_inner(2), walk_inner(3), walk_inner(40)]

let noise_inner =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_inner =
    "inner " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_inner)(kept_inner)) + "#" + Ashes.Text.fromInt(noise_inner)

let recursive loop_lone i n st =
    if i == n
    then
        let w =
            (st, match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o)
        in
            match w with
                | (a, b) -> [b, a]
    else
        loop_lone(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_lone n =
    900
    |> mk
    |> loop_lone(0)(n)

let showRes_lone v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let kept_lone = [walk_lone(0), walk_lone(1), walk_lone(2), walk_lone(3), walk_lone(40)]

let noise_lone =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_lone =
    "lone " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_lone)(kept_lone)) + "#" + Ashes.Text.fromInt(noise_lone)

let recursive loop_lst2 i n st =
    if i == n
    then
        let w =
            ([st, match st with
                | Fn(s, f) -> Plain(s)
                | Plain(s) ->
                    Fn(s)(given (u: Unit) -> s)], i)
        in
            match w with
                | (a, b) ->
                    if b == 2
                    then []
                    else a
    else
        loop_lst2(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_lst2 n =
    900
    |> mk
    |> loop_lst2(0)(n)

let showRes_lst2 v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let kept_lst2 = [walk_lst2(0), walk_lst2(1), walk_lst2(2), walk_lst2(3), walk_lst2(40)]

let noise_lst2 =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_lst2 =
    "lst2 " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_lst2)(kept_lst2)) + "#" + Ashes.Text.fromInt(noise_lst2)

let recursive loop_lst i n st =
    if i == n
    then
        let w = ([st], i)
        in
            match w with
                | (a, b) ->
                    if b == 2
                    then []
                    else a
    else
        loop_lst(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_lst n =
    900
    |> mk
    |> loop_lst(0)(n)

let showRes_lst v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let kept_lst = [walk_lst(0), walk_lst(1), walk_lst(2), walk_lst(3), walk_lst(40)]

let noise_lst =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_lst =
    "lst " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_lst)(kept_lst)) + "#" + Ashes.Text.fromInt(noise_lst)

let recursive loop_mat i n st =
    if i == n
    then
        let w =
            (match i % 3 with
                | 0 -> st
                | 1 ->
                    match st with
                        | Fn(s, f) ->
                            Fn(s)(given (u: Unit) -> f(Unit) + "!")
                        | o -> o
                | _ ->
                    match st with
                        | Fn(s, f) -> Plain(s)
                        | Plain(s) ->
                            Fn(s)(given (u: Unit) -> s), i)
        in
            match w with
                | (a, b) -> a
    else
        loop_mat(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_mat n =
    900
    |> mk
    |> loop_mat(0)(n)

let showRes_mat v = show(v)

let kept_mat = [walk_mat(0), walk_mat(1), walk_mat(2), walk_mat(3), walk_mat(40)]

let noise_mat =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_mat =
    "mat " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_mat)(kept_mat)) + "#" + Ashes.Text.fromInt(noise_mat)

let recursive loop_nested i n st =
    if i == n
    then
        let w =
            ((i, st), (match st with
                | Fn(s, f) -> Plain(s)
                | Plain(s) ->
                    Fn(s)(given (u: Unit) -> s), "z"))
        in
            match w with
                | (a, b) -> (a, b)
    else
        loop_nested(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_nested n =
    900
    |> mk
    |> loop_nested(0)(n)

let showRes_nested v =
    match v with
        | ((k, q), (r, z)) -> Ashes.Text.fromInt(k) + show(q) + show(r) + z

let kept_nested = [walk_nested(0), walk_nested(1), walk_nested(2), walk_nested(3), walk_nested(40)]

let noise_nested =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_nested =
    "nested " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_nested)(kept_nested)) + "#" + Ashes.Text.fromInt(noise_nested)

let recursive loop_part i n st =
    if i == n
    then
        let w =
            (match st with
                | Fn(s, f) ->
                    Fn(s)(given (u: Unit) -> f(Unit) + "!")
                | o -> o, i)
        in
            match w with
                | (a, b) -> a
    else
        loop_part(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_part n =
    900
    |> mk
    |> loop_part(0)(n)

let showRes_part v = show(v)

let kept_part = [walk_part(0), walk_part(1), walk_part(2), walk_part(3), walk_part(40)]

let noise_part =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_part =
    "part " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_part)(kept_part)) + "#" + Ashes.Text.fromInt(noise_part)

let recursive loop_partq i n st =
    if i == n
    then
        let w =
            (match st with
                | Fn(s, f) -> Plain(s)
                | Plain(s) ->
                    Fn(s)(given (u: Unit) -> s), i)
        in
            match w with
                | (a, b) -> a
    else
        loop_partq(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_partq n =
    900
    |> mk
    |> loop_partq(0)(n)

let showRes_partq v = show(v)

let kept_partq = [walk_partq(0), walk_partq(1), walk_partq(2), walk_partq(3), walk_partq(40)]

let noise_partq =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_partq =
    "partq " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_partq)(kept_partq)) + "#" + Ashes.Text.fromInt(noise_partq)

let recursive loop_self i n st =
    if i == n
    then
        let w = (st, i)
        in
            match w with
                | (a, b) -> a
    else
        loop_self(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let walk_self n =
    900
    |> mk
    |> loop_self(0)(n)

let showRes_self v = show(v)

let kept_self = [walk_self(0), walk_self(1), walk_self(2), walk_self(3), walk_self(40)]

let noise_self =
    []
    |> burn(300)
    |> Ashes.Collection.List.length

let out_self =
    "self " + Ashes.Text.join("#")(Ashes.Collection.List.map(showRes_self)(kept_self)) + "#" + Ashes.Text.fromInt(noise_self)

[out_boxed, out_boxrec, out_ctor, out_ctorp, out_fun, out_iff, out_inner, out_lone, out_lst2, out_lst, out_mat, out_nested, out_part, out_partq, out_self]
|> Ashes.Text.join(" ")
|> Ashes.IO.print
