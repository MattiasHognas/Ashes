// expect: 51y2 51y0
// A let-bound call handed only a scalar measured from a fresh list of strings (`fromInt(n +
// len(junk))`) cannot return a view of the list's bytes, so the list is released when the scope
// returns; the result is read after 1,000 further allocations.
type W =
    | W(List(Str), Int -> Int)

type T(a) =
    | L(a)
    | N(T(List(a)))

let churn n =
    (let recursive go k acc =
        match k with
            | 0 -> acc
            | _ -> go(k - 1)(Ashes.Text.fromInt(k) :: acc)
    in go(n)([]))

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let mk n =
    (let junk = churn(50)
    in
        let s = Ashes.Text.fromInt(n + len(junk))
        in
            W([s, "y"])(given (x) -> x + 1))

let mkNested n =
    (let junk = churn(50)
    in
        let s = Ashes.Text.fromInt(n + len(junk))
        in N(N(L([[s, "y"]]))))

let show w =
    match w with
        | W(a :: b :: _, f) ->
            a + b + Ashes.Text.fromInt(f(1))
        | _ -> "?"

let showNested t =
    match t with
        | N(N(L(xss))) ->
            match xss with
                | (a :: b :: _) :: _ -> a + b
                | _ -> "?"
        | _ -> "?"

let t = mk(1)

let u = mkNested(1)

let noise = churn(1000)
in Ashes.IO.print(show(t) + " " + showNested(u) + Ashes.Text.fromInt(len(noise) - 1000))
