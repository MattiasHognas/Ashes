// expect: 2022|a=8,b=7,c=7|a=7,b=7,c=7|1000
// A generic loop calls an Eq-constrained helper as its back-edge argument, so the helper's specialization
// is lowered from inside that argument. The helper's result cell over its matched tail takes a duplicate
// of the tail, which goes to an owned slot released behind the copy that normalizes the result. The
// specialization lowered with the caller's argument retain frame still active skipped that slot, and the
// tail stayed retained forever. The source list is still read after the call and after further
// allocations, so an early release of the shared tail would show here.
let recursive setAssociation key value entries =
    match entries with
        | [] -> [(key, value)]
        | (k, v) :: tail ->
            if k == key
            then (key, value) :: tail
            else (k, v) :: setAssociation(key)(value)(tail)

let recursive recordAll keys facts saved =
    match keys with
        | [] -> saved
        | key :: tail ->
            saved
            |> setAssociation(key)(facts)
            |> recordAll(tail)(facts)

let recursive render (saved: List((Str, Int))) =
    match saved with
        | [] -> ""
        | (name, value) :: [] -> name + "=" + Ashes.Text.fromInt(value)
        | (name, value) :: rest -> name + "=" + Ashes.Text.fromInt(value) + "," + render(rest)

let recursive total (saved: List((Str, Int))) (acc: Int) =
    match saved with
        | [] -> acc
        | (_, value) :: rest -> total(rest)(acc + value)

let freshTotal (n: Int) =
    total(recordAll(["a" + Ashes.Text.fromInt(n - n), "b" + "", "a" + Ashes.Text.fromInt(n - n)])(7)([]))(0)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "x" :: acc)

let recursive length (items: List(Str)) (acc: Int) =
    match items with
        | [] -> acc
        | _ :: rest -> length(rest)(acc + 1)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let base = recordAll(["a" + "", "b" + "", "a" + "", "c" + ""])(7)([])
        in
            let updated = recordAll(["a" + ""])(8)(base)
            in
                let noise = churn(1000)([])
                in repeat(n - 1)(acc + total(updated)(0) - total(base)(0) + length(noise)(0) - 1000 + freshTotal(n) - 14)

let base = recordAll(["a" + "", "b" + "", "a" + "", "c" + ""])(7)([])

let updated = recordAll(["a" + ""])(8)(base)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total(updated)(0) + repeat(2000)(0)) + "|" + render(updated) + "|" + render(base) + "|" + Ashes.Text.fromInt(length(noise)(0)))
