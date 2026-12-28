// expect: closure 42; closure_same 35; ctor 21; ctor_fresh 21; ctor_ok 14; ctor_over 35; ctor_same 21; ctor_some 21; ctor_twofresh 28; ctor_twolist 28; float_bool 20; in_list 28; in_tuple 35; in_tuple_fresh 35; late_read 49; list_empty 14; list_fresh 28; list_lit 21; list_matched 21; list_owner 21; list_owner_read 35; list_same 21; nested_ctor_list 35; nested_direct 35; nested_tuple_ctor 49; scalar 21; scalar_first 35; scalar_read 35; text_fresh 21; text_lit 35; text_same 28; tuple_fresh 28; tuple_scalar 35; tuple_text 28; two_ctors 49
// A constructor over a text matched out of the loop's parameter, inside a tuple the let only takes
// apart again: the text is given back every turn, whatever stands beside the constructor (a scalar,
// a text, a list, a closure, another constructor, a tuple) and wherever in the tuple it stands.
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Over(Maybe(Str))
    | Fn(Int -> Int)

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Over(_) -> 2
        | Fn(f) -> f(0)

let recursive k_closure i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w =
                    (Name(r), given (k: Int) -> k + i)
                in
                    k_closure(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, f) -> weight(a) + f(1)))

let recursive k_closure_same i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w =
                    (Name(r), given (k: Int) -> k + Ashes.Text.byteLength(r))
                in
                    k_closure_same(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, f) -> weight(a) + f(1)))

let recursive k_ctor i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), Name("p"))
                in
                    k_ctor(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + weight(b)))

let recursive k_ctor_fresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w =
                    (Name(r), i
                    |> Ashes.Text.fromInt
                    |> Name)
                in
                    k_ctor_fresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + weight(b)))

let recursive k_ctor_ok i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Ok(r), i)
                in
                    k_ctor_ok(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) ->
                            match a with
                                | Ok(s) -> Ashes.Text.byteLength(s)
                                | Error(_) -> b))

let recursive k_ctor_over i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Over(Some(r)), i)
                in
                    k_ctor_over(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> b + weight(a)))

let recursive k_ctor_same i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), Two(r)(["p"]))
                in
                    k_ctor_same(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + weight(b)))

let recursive k_ctor_some i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Some(r), i)
                in
                    k_ctor_some(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) ->
                            match a with
                                | Some(s) -> b
                                | None -> 0))

let recursive k_ctor_twofresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Two(r)([Ashes.Text.fromInt(i)]), i)
                in
                    k_ctor_twofresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> b + weight(a)))

let recursive k_ctor_twolist i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Two(r)([r]), i)
                in
                    k_ctor_twolist(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> b + weight(a)))

let recursive k_float_bool i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), i == 2, 1.5)
                in
                    k_float_bool(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b, _) ->
                            if b
                            then weight(a)
                            else 3))

let recursive k_in_list i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ([Name(r)], i)
                in
                    k_in_list(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> Ashes.Collection.List.length(a) + b))

let recursive k_in_tuple i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ((Name(r), i), 1)
                in
                    k_in_tuple(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | ((a, b), _) -> weight(a) + b))

let recursive k_in_tuple_fresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ((Name(r), i), cells(1)([]))
                in
                    k_in_tuple_fresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | ((a, b), _) -> weight(a) + b))

let recursive k_late_read i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), i)
                in
                    k_late_read(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) ->
                            weight(a) + Ashes.Collection.List.length(cells(3)([])) + weight(a)))

let recursive k_list_empty i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), [])
                in
                    k_list_empty(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, _) -> weight(a)))

let recursive k_list_fresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), cells(2)([]))
                in
                    k_list_fresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Collection.List.length(b)))

let recursive k_list_lit i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), ["x"])
                in
                    k_list_lit(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Collection.List.length(b)))

let recursive k_list_matched i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), inner)
                in
                    k_list_matched(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Collection.List.length(b)))

let recursive k_list_owner i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ([r], i)
                in
                    k_list_owner(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (_, b) -> b))

let recursive k_list_owner_read i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (["a", r], i)
                in
                    k_list_owner_read(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> b + Ashes.Collection.List.length(a)))

let recursive k_list_same i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), [r])
                in
                    k_list_same(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Collection.List.length(b)))

let recursive k_nested_ctor_list i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ([Over(Some(r)), Name("q"), Two(r)([])], i)
                in
                    k_nested_ctor_list(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) ->
                            b + (match a with
                                | h :: _ -> weight(h)
                                | [] -> 0)))

let recursive k_nested_direct i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = ((r, i), 1)
                in
                    k_nested_direct(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | ((a, b), _) -> b + Ashes.Text.byteLength(a)))

let recursive k_nested_tuple_ctor i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (i, (Name(r), r))
                in
                    k_nested_tuple_ctor(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (b, (a, s)) -> b + weight(a) + Ashes.Text.byteLength(s)))

let recursive k_scalar i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), i)
                in
                    k_scalar(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (_, b) -> b))

let recursive k_scalar_first i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (i, Name(r))
                in
                    k_scalar_first(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (b, a) -> b + weight(a)))

let recursive k_scalar_read i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), i)
                in
                    k_scalar_read(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> b + weight(a)))

let recursive k_text_fresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), Ashes.Text.fromInt(i))
                in
                    k_text_fresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Text.byteLength(b)))

let recursive k_text_lit i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), "lit")
                in
                    k_text_lit(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Text.byteLength(b)))

let recursive k_text_same i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), r)
                in
                    k_text_same(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b) -> weight(a) + Ashes.Text.byteLength(b)))

let recursive k_tuple_fresh i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), (cells(1)([]), 2))
                in
                    k_tuple_fresh(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, (_, b)) -> weight(a) + b))

let recursive k_tuple_scalar i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), (i, 2))
                in
                    k_tuple_scalar(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, (b, _)) -> weight(a) + b))

let recursive k_tuple_text i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), (r, 2))
                in
                    k_tuple_text(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, (_, b)) -> weight(a) + b))

let recursive k_two_ctors i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, inner) ->
                let w = (Name(r), Over(Some(r)), i)
                in
                    k_two_ctors(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, c, b) -> b + weight(a) + weight(c)))

let start (k: Int) = (Ashes.Text.fromInt(k), cells(1)([]))

let show (k: Int) = Ashes.Text.fromInt(k)

let results =
    ["closure " + show(k_closure(0)(7)(start(50))(0)), "closure_same " + show(k_closure_same(0)(7)(start(50))(0)), "ctor " + show(k_ctor(0)(7)(start(50))(0)), "ctor_fresh " + show(k_ctor_fresh(0)(7)(start(50))(0)), "ctor_ok " + show(k_ctor_ok(0)(7)(start(50))(0)), "ctor_over " + show(k_ctor_over(0)(7)(start(50))(0)), "ctor_same " + show(k_ctor_same(0)(7)(start(50))(0)), "ctor_some " + show(k_ctor_some(0)(7)(start(50))(0)), "ctor_twofresh " + show(k_ctor_twofresh(0)(7)(start(50))(0)), "ctor_twolist " + show(k_ctor_twolist(0)(7)(start(50))(0)), "float_bool " + show(k_float_bool(0)(7)(start(50))(0)), "in_list " + show(k_in_list(0)(7)(start(50))(0)), "in_tuple " + show(k_in_tuple(0)(7)(start(50))(0)), "in_tuple_fresh " + show(k_in_tuple_fresh(0)(7)(start(50))(0)), "late_read " + show(k_late_read(0)(7)(start(50))(0)), "list_empty " + show(k_list_empty(0)(7)(start(50))(0)), "list_fresh " + show(k_list_fresh(0)(7)(start(50))(0)), "list_lit " + show(k_list_lit(0)(7)(start(50))(0)), "list_matched " + show(k_list_matched(0)(7)(start(50))(0)), "list_owner " + show(k_list_owner(0)(7)(start(50))(0)), "list_owner_read " + show(k_list_owner_read(0)(7)(start(50))(0)), "list_same " + show(k_list_same(0)(7)(start(50))(0)), "nested_ctor_list " + show(k_nested_ctor_list(0)(7)(start(50))(0)), "nested_direct " + show(k_nested_direct(0)(7)(start(50))(0)), "nested_tuple_ctor " + show(k_nested_tuple_ctor(0)(7)(start(50))(0)), "scalar " + show(k_scalar(0)(7)(start(50))(0)), "scalar_first " + show(k_scalar_first(0)(7)(start(50))(0)), "scalar_read " + show(k_scalar_read(0)(7)(start(50))(0)), "text_fresh " + show(k_text_fresh(0)(7)(start(50))(0)), "text_lit " + show(k_text_lit(0)(7)(start(50))(0)), "text_same " + show(k_text_same(0)(7)(start(50))(0)), "tuple_fresh " + show(k_tuple_fresh(0)(7)(start(50))(0)), "tuple_scalar " + show(k_tuple_scalar(0)(7)(start(50))(0)), "tuple_text " + show(k_tuple_text(0)(7)(start(50))(0)), "two_ctors " + show(k_two_ctors(0)(7)(start(50))(0))]

results
|> Ashes.Text.join("; ")
|> Ashes.IO.print
