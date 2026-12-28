// expect: a|t2|a|t0 / a|t2,a|a|t0,a / a|t2|a|t0 / a|t2t3|a|t0t1 / t103,t3|t2|t101,t1|t0 / a|t2|a|t0 / jt3|a|a|jt1 / a|t2|kt1|a
// An arm on a fresh list of lists binds, with a let, a match on the inner list whose arm builds a value over a pattern binding, and returns that let or the function's parameter: the matched list is kept until the result is read, here after 1,000 further allocations. The value is a one-element list, a cell onto the parameter, an Option, a constructor over the head and the tail, a cell of a second let onto the first, a list bound two matches deep, a constructor taking the fields of one matched out of a pair, and the same with the let around the if.
let tx i = "t" + Ashes.Text.fromInt(i)

let mks i = [[tx(i), tx(i + 1)], [tx(i + 100)]]

let mk3 i = [mks(i), mks(i + 10)]

type Item =
    | Leaf(Str)
    | Node(Str, List(Str))

let nm v =
    match v with
        | Leaf(s) -> s
        | Node(s, js) -> s + Ashes.Text.join("")(js)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(tx(n) :: acc)

let single i st =
    match mks(i) with
        | x :: _ ->
            let a =
                match x with
                    | h :: _ -> [h]
                    | [] -> []
            in
                if i % 2 == 0
                then a
                else st
        | _ -> st

let onto i st =
    match mks(i) with
        | x :: _ ->
            let a =
                match x with
                    | h :: _ -> h :: st
                    | [] -> []
            in
                if i % 2 == 0
                then a
                else st
        | _ -> st

let option i st =
    match mks(i) with
        | x :: _ ->
            let a =
                match x with
                    | h :: _ -> Some(h)
                    | [] -> None
            in
                if i % 2 == 0
                then a
                else st
        | _ -> st

let node i st =
    match mks(i) with
        | x :: _ ->
            let a =
                match x with
                    | h :: t -> Node(h)(t)
                    | [] -> st
            in
                if i % 2 == 0
                then a
                else st
        | _ -> st

let twoLets i st =
    match mks(i) with
        | x :: y :: _ ->
            let a =
                match x with
                    | h :: _ -> [h]
                    | [] -> []
            in
                let b =
                    match y with
                        | k :: _ -> k :: a
                        | [] -> a
                in
                    if i % 2 == 0
                    then a
                    else b
        | _ -> st

let deeper i st =
    match mk3(i) with
        | w :: _ ->
            let a =
                match w with
                    | x :: _ ->
                        let b =
                            match x with
                                | h :: _ -> [h]
                                | [] -> []
                        in b
                    | [] -> []
            in
                if i % 2 == 0
                then a
                else st
        | _ -> st

let pr i =
    if i % 2 == 0
    then
        (tx(i), Node(tx(i))([tx(i + 1)]))
    else
        (tx(i), i
        |> tx
        |> Leaf)

let moved i st =
    match pr(i) with
        | (_, x) ->
            let a =
                match x with
                    | Leaf(s) -> Node("j")([s])
                    | Node(s, js) -> Node("j")(js)
            in
                if i % 3 == 0
                then a
                else st

let letAroundIf i st =
    match pr(i) with
        | (_, x) ->
            let r =
                if i % 3 == 0
                then st
                else
                    match x with
                        | Leaf(s) -> Node("k")([s])
                        | Node(s, js) -> Leaf(s)
            in r

let recursive run step show i n st acc =
    if i == n
    then Ashes.Text.join("|")(acc)
    else
        let r = step(i)(st)
        in
            let c = churn(1000)([])
            in
                if Ashes.Collection.List.length(c) == 1000
                then run(step)(show)(i + 1)(n)(st)(show(r) :: acc)
                else "churn"

let texts r = Ashes.Text.join(",")(r)

let optionText r =
    match r with
        | Some(s) -> s
        | None -> "-"

Ashes.IO.print(run(single)(texts)(0)(4)(["a"])([]) + " / " + run(onto)(texts)(0)(4)(["a"])([]) + " / " + run(option)(optionText)(0)(4)(Some("a"))([]) + " / " + run(node)(nm)(0)(4)(Leaf("a"))([]) + " / " + run(twoLets)(texts)(0)(4)(["a"])([]) + " / " + run(deeper)(texts)(0)(4)(["a"])([]) + " / " + run(moved)(nm)(0)(4)(Leaf("a"))([]) + " / " + run(letAroundIf)(nm)(0)(4)(Leaf("a"))([]))
