package com.halcyon.player;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Typeface;
import android.inputmethodservice.InputMethodService;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.view.HapticFeedbackConstants;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputMethodManager;

import java.util.ArrayList;

/**
 * Phoenix's keyboard: flat, square keys in the colours of Phoenix's theme, the key under the finger in the accent
 * colour. Letters, two pages of symbols, and a pad for numbers and phone numbers. Holding a key down gives its other
 * forms (the number on the top row, accented letters, more punctuation on the full stop); holding the space bar
 * gives Android's list of keyboards, and sliding along it moves the cursor. It does not suggest or correct words.
 *
 * Like the navigation bar it is plain Java and uses nothing of Phoenix's own: Android asks for the keyboard before
 * the phone is first unlocked (to type the phone's password), when Phoenix's files can't be read. The colours come
 * from the small store Android leaves open then (Boot.cs keeps them there).
 */
public class Keyboard extends InputMethodService {
    private Board board;

    @Override public View onCreateInputView() {
        board = new Board(this);
        return board;
    }

    /** The screen went off: the keyboard is put away, so it isn't still there over the lock screen when it comes on. */
    private final android.content.BroadcastReceiver screenOff = new android.content.BroadcastReceiver() {
        @Override public void onReceive(Context context, android.content.Intent intent) {
            try { requestHideSelf(0); } catch (Throwable ignored) { }
        }
    };

    @Override public void onCreate() {
        super.onCreate();
        try { registerReceiver(screenOff, new android.content.IntentFilter(android.content.Intent.ACTION_SCREEN_OFF)); } catch (Throwable ignored) { }
    }

    @Override public void onDestroy() {
        try { unregisterReceiver(screenOff); } catch (Throwable ignored) { }
        super.onDestroy();
    }

    @Override public void onStartInputView(EditorInfo info, boolean restarting) {
        super.onStartInputView(info, restarting);
        if (board == null) return;
        board.start(info);
        board.lookAgain();
        try {
            // the strip under the keys, where Android's navigation buttons are, in the same colour
            Window w = getWindow().getWindow();
            if (w != null) w.setNavigationBarColor(board.bg);
        } catch (Throwable ignored) { }
    }

    @Override public void onFinishInputView(boolean finishing) {
        if (board != null) board.letGo();
        super.onFinishInputView(finishing);
    }

    @Override public void onUpdateSelection(int oldStart, int oldEnd, int newStart, int newEnd, int candidatesStart, int candidatesEnd) {
        super.onUpdateSelection(oldStart, oldEnd, newStart, newEnd, candidatesStart, candidatesEnd);
        if (board != null) board.capitals();
    }

    /** Sideways the keyboard stays a keyboard: Android's full-screen typing page is never used. */
    @Override public boolean onEvaluateFullscreenMode() { return false; }

    /**
     * The view is taller than the keys by a strip above them, where the letter under the finger and a key's other
     * forms are shown over the app. Android is told that the keyboard starts below that strip, and that only the
     * keys take touches.
     */
    @Override public void onComputeInsets(Insets out) {
        super.onComputeInsets(out);
        if (board == null || !isInputViewShown() || board.getHeight() == 0) return;
        int[] at = new int[2];
        board.getLocationInWindow(at);
        int top = at[1] + board.headroom;
        out.contentTopInsets = top;
        out.visibleTopInsets = top;
        out.touchableInsets = Insets.TOUCHABLE_INSETS_REGION;
        View decor = getWindow().getWindow().getDecorView();
        out.touchableRegion.set(0, top, decor.getWidth(), decor.getHeight());
    }

    // ---------------------------------------------------------------------------------------------------------

    private static final int SHIFT = 1, DELETE = 2, ENTER = 3, SPACE = 4, SYMBOLS = 5, LETTERS = 6, MORE = 7, LESS = 8;

    private static final String[] ABC = { "q w e r t y u i o p", "a s d f g h j k l", "{shift} z x c v b n m {del}", "{sym} , {space} . {enter}" };
    private static final String[] SYM = { "1 2 3 4 5 6 7 8 9 0", "@ # $ % & * - + ( )", "{more} ! \" ' : ; / ? {del}", "{abc} , {space} . {enter}" };
    private static final String[] SYM2 = { "~ ` | • √ π ÷ × ¶ ∆", "£ ¢ € ¥ ^ ° = { } \\", "{less} _ < > [ ] © ® {del}", "{abc} , {space} . {enter}" };
    private static final String[] NUMBERS = { "1 2 3 -", "4 5 6 /", "7 8 9 {del}", ", 0 . {enter}" };
    private static final String[] PHONE = { "1 2 3 +", "4 5 6 #", "7 8 9 {del}", "* 0 , {enter}" };

    /** A key's other forms, given when it is held down. The top row's start with its number. */
    private static String others(String key) {
        switch (key) {
            case "q": return "1";
            case "w": return "2";
            case "e": return "3éèêëēę";
            case "r": return "4";
            case "t": return "5";
            case "y": return "6ýÿ";
            case "u": return "7úüùûū";
            case "i": return "8íïìîī";
            case "o": return "9óöòôøœõ";
            case "p": return "0";
            case "a": return "áäàâåæãā";
            case "s": return "ßśš";
            case "d": return "ð";
            case "l": return "ł";
            case "z": return "žźż";
            case "c": return "çćč";
            case "n": return "ñń";
            case ".": return "?!:;'\"-@";
            case ",": return ";:'\"";
            case "-": return "_–—";
            case "0": return "°";
            case "$": return "€£¥¢";
            case "?": return "¿";
            case "!": return "¡";
            case "\"": return "“”«»";
            case "'": return "‘’";
            case "/": return "\\";
            case "(": return "[{<";
            case ")": return "]}>";
            case "&": return "§";
            case "%": return "‰";
            case "*": return "†★";
            case "+": return "±";
        }
        return null;
    }

    private static final class Key {
        String text = "";      // what an ordinary key types
        int kind;              // 0: an ordinary key; otherwise SHIFT, DELETE, ...
        float weight = 1;
        String more;           // its other forms, or null
        float x, y, w, h;      // where it is drawn
        float left, right;     // the stretch of its row that counts as this key
    }

    static final class Board extends View {
        private final Keyboard service;
        private final float dp;
        private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG), text = new Paint(Paint.ANTI_ALIAS_FLAG), line = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path path = new Path();
        private final Handler main = new Handler(Looper.getMainLooper());
        private final Typeface light = Typeface.create("sans-serif-light", Typeface.NORMAL), regular = Typeface.create("sans-serif", Typeface.NORMAL);

        int bg = 0xFF141414;
        private int fg = 0xFFF2F2F2, dim = 0xFFA6A6A6, accent = 0xFFE0447C, keyBg, keyBgSoft;

        int headroom;
        private int rowH, gap, padTop, padBottom;
        private int underneath, besideLeft, besideRight;   // what Android's navigation bar and the screen's cut-out take
        private String[] layout = ABC;
        private final ArrayList<ArrayList<Key>> rows = new ArrayList<ArrayList<Key>>();

        private EditorInfo editor;
        private boolean password, sentences, pad;
        private String enterWord = "";
        private int shift;              // 0 small letters, 1 the next letter a capital, 2 capitals until pressed again
        private boolean shiftByHand;    // the capital was asked for, rather than given at the start of a sentence
        private long shiftAt;

        private int finger = -1;        // the pointer whose key is down
        private Key down;
        private float downX;
        private boolean held;           // the key's other forms are showing
        private int chosen;             // which of them the finger is over
        private float stripX, stripY, cellW;
        private boolean stripBackwards;
        private boolean sliding;        // the space bar is moving the cursor
        private float slideX;
        private int repeats;

        private final Runnable hold = new Runnable() { public void run() { holdDown(); } };
        private final Runnable repeat = new Runnable() { public void run() { again(); } };

        Board(Keyboard service) {
            super(service);
            this.service = service;
            dp = getResources().getDisplayMetrics().density;
            line.setStyle(Paint.Style.STROKE);
            line.setStrokeCap(Paint.Cap.SQUARE);
            line.setStrokeJoin(Paint.Join.MITER);
            text.setTextAlign(Paint.Align.CENTER);
            setHapticFeedbackEnabled(true);
            colours();
            sizes();
            build();
        }

        // ---------- colours and sizes ----------

        private static int mix(int a, int b, float t) {
            return Color.rgb((int) (Color.red(a) + (Color.red(b) - Color.red(a)) * t), (int) (Color.green(a) + (Color.green(b) - Color.green(a)) * t),
                    (int) (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * t));
        }

        /** Phoenix's colours, from where they can be read whether or not the phone has been unlocked yet. */
        private void colours() {
            try {
                SharedPreferences kept = getContext().createDeviceProtectedStorageContext().getSharedPreferences("boot", Context.MODE_PRIVATE);
                if (kept.contains("bg")) {
                    bg = kept.getInt("bg", bg) | 0xFF000000;
                    fg = kept.getInt("fg", fg) | 0xFF000000;
                    dim = kept.getInt("dim", dim) | 0xFF000000;
                    accent = kept.getInt("accent", accent) | 0xFF000000;
                }
            } catch (Throwable ignored) { }
            keyBg = mix(bg, fg, 0.16f);
            keyBgSoft = mix(bg, fg, 0.08f);
        }

        private void sizes() {
            boolean sideways = getResources().getConfiguration().orientation == Configuration.ORIENTATION_LANDSCAPE;
            rowH = (int) ((sideways ? 42 : 54) * dp);
            gap = Math.max(2, (int) (3 * dp));
            padTop = (int) (4 * dp);
            padBottom = (int) ((sideways ? 3 : 8) * dp);
            headroom = rowH + (int) (10 * dp);
        }

        @Override protected void onConfigurationChanged(Configuration newConfig) {
            super.onConfigurationChanged(newConfig);
            sizes();
            requestLayout();
        }

        @Override protected void onMeasure(int widthSpec, int heightSpec) {
            // what is under the keyboard is read as it is measured, not only when Android says it changed: asking
            // for a new layout from inside that message is sometimes not acted on, and the keys stay where they were
            try {
                WindowInsets now = getRootWindowInsets();
                if (now != null) read(now);
            } catch (Throwable ignored) { }
            setMeasuredDimension(MeasureSpec.getSize(widthSpec), headroom + padTop + 4 * rowH + padBottom + underneath);
        }

        /**
         * Since Android 15 a keyboard's window reaches under the navigation bar, and the keyboard has to keep its keys
         * clear of it itself (an older Android does that for it, and says there is nothing to keep clear of).
         */
        @Override public WindowInsets onApplyWindowInsets(WindowInsets insets) {
            keepClear(insets);
            return insets;
        }

        /**
         * Asked again each time the keyboard comes up: the bar may have changed since Android last said (three
         * buttons to gestures or back), and Android doesn't always say again by itself.
         */
        void lookAgain() {
            try {
                WindowInsets now = getRootWindowInsets();
                if (now != null) keepClear(now);
                requestApplyInsets();
            } catch (Throwable ignored) { }
        }

        @Override protected void onAttachedToWindow() {
            super.onAttachedToWindow();
            lookAgain();
        }

        private void keepClear(WindowInsets insets) {
            if (!read(insets)) return;
            place();
            requestLayout();
            invalidate();
            // and once more when the present pass is over, in case this was called in the middle of one
            post(new Runnable() { public void run() { requestLayout(); } });
        }

        /** Takes in what the bars and the cut-out take; true if any of it changed. */
        private boolean read(WindowInsets insets) {
            int left, right, bottom;
            if (android.os.Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                left = bars.left; right = bars.right; bottom = bars.bottom;
                // with gesture navigation Android draws a strip of its own along the bottom of a keyboard's window
                // (put the keyboard away, change keyboard), and counts it as a caption bar: the taller of the two
                bottom = Math.max(bottom, insets.getInsets(WindowInsets.Type.captionBar()).bottom);
            } else {
                left = insets.getSystemWindowInsetLeft(); right = insets.getSystemWindowInsetRight(); bottom = insets.getSystemWindowInsetBottom();
            }
            if (left == besideLeft && right == besideRight && bottom == underneath) return false;
            besideLeft = left; besideRight = right; underneath = bottom;
            return true;
        }

        @Override protected void onSizeChanged(int w, int h, int oldW, int oldH) { place(); }

        // ---------- the keys ----------

        private void build() {
            rows.clear();
            pad = layout == NUMBERS || layout == PHONE;
            for (String line : layout) {
                ArrayList<Key> row = new ArrayList<Key>();
                for (String name : line.split(" ")) {
                    Key k = new Key();
                    if (name.length() > 1 && name.charAt(0) == '{') {
                        switch (name) {
                            case "{shift}": k.kind = SHIFT; break;
                            case "{del}": k.kind = DELETE; break;
                            case "{enter}": k.kind = ENTER; break;
                            case "{space}": k.kind = SPACE; break;
                            case "{sym}": k.kind = SYMBOLS; break;
                            case "{abc}": k.kind = LETTERS; break;
                            case "{more}": k.kind = MORE; break;
                            default: k.kind = LESS; break;
                        }
                        k.weight = pad ? 1 : k.kind == SPACE ? 4.5f : k.kind == ENTER ? 2 : 1.5f;
                    } else {
                        k.text = name;
                        k.more = pad ? null : others(name);
                    }
                    row.add(k);
                }
                rows.add(row);
            }
            // where a web address or an e-mail address is being typed, the comma gives way to what those need
            if (!pad && editor != null) {
                int variation = editor.inputType & InputType.TYPE_MASK_VARIATION;
                boolean isText = (editor.inputType & InputType.TYPE_MASK_CLASS) == InputType.TYPE_CLASS_TEXT;
                String instead = !isText ? null : variation == InputType.TYPE_TEXT_VARIATION_URI ? "/"
                        : variation == InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS || variation == InputType.TYPE_TEXT_VARIATION_WEB_EMAIL_ADDRESS ? "@" : null;
                if (instead != null && layout == ABC)
                    for (Key k : rows.get(3)) if (k.text.equals(",")) { k.text = instead; k.more = instead.equals("/") ? ":.-_" : "._-+"; }
            }
            place();
            invalidate();
        }

        /** Each row is laid out across the width; a row with fewer keys than the widest is centred. */
        private void place() {
            int width = getWidth() - besideLeft - besideRight;
            if (width <= 0) return;
            float widest = 0;
            for (ArrayList<Key> row : rows) { float sum = 0; for (Key k : row) sum += k.weight; widest = Math.max(widest, sum); }
            float unit = (width - gap) / widest;
            float y = headroom + padTop;
            for (ArrayList<Key> row : rows) {
                float sum = 0;
                for (Key k : row) sum += k.weight;
                float x = besideLeft + gap / 2f + (widest - sum) * unit / 2;
                for (int i = 0; i < row.size(); i++) {
                    Key k = row.get(i);
                    k.left = i == 0 ? 0 : x;
                    k.x = x + gap / 2f; k.y = y + gap / 2f; k.w = k.weight * unit - gap; k.h = rowH - gap;
                    x += k.weight * unit;
                    k.right = i == row.size() - 1 ? getWidth() : x;
                }
                y += rowH;
            }
            cellW = (width - gap) / 10f;
        }

        private Key at(float x, float y) {
            int r = (int) Math.floor((y - headroom - padTop) / rowH);
            r = Math.max(0, Math.min(rows.size() - 1, r));
            for (Key k : rows.get(r)) if (x >= k.left && x < k.right) return k;
            ArrayList<Key> row = rows.get(r);
            return row.get(row.size() - 1);
        }

        // ---------- what is being typed into ----------

        void start(EditorInfo info) {
            editor = info;
            colours();
            letGo();
            int type = info.inputType, kind = type & InputType.TYPE_MASK_CLASS, variation = type & InputType.TYPE_MASK_VARIATION;
            password = kind == InputType.TYPE_CLASS_TEXT && (variation == InputType.TYPE_TEXT_VARIATION_PASSWORD
                        || variation == InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD || variation == InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD)
                    || kind == InputType.TYPE_CLASS_NUMBER && variation == InputType.TYPE_NUMBER_VARIATION_PASSWORD;
            sentences = kind == InputType.TYPE_CLASS_TEXT && !password && (type & InputType.TYPE_TEXT_FLAG_CAP_SENTENCES) != 0;
            layout = kind == InputType.TYPE_CLASS_PHONE ? PHONE : kind == InputType.TYPE_CLASS_NUMBER || kind == InputType.TYPE_CLASS_DATETIME ? NUMBERS : ABC;

            enterWord = "";
            if ((info.imeOptions & EditorInfo.IME_FLAG_NO_ENTER_ACTION) == 0)
                switch (info.imeOptions & EditorInfo.IME_MASK_ACTION) {
                    case EditorInfo.IME_ACTION_GO: enterWord = "go"; break;
                    case EditorInfo.IME_ACTION_SEARCH: enterWord = "search"; break;
                    case EditorInfo.IME_ACTION_SEND: enterWord = "send"; break;
                    case EditorInfo.IME_ACTION_NEXT: enterWord = "next"; break;
                    case EditorInfo.IME_ACTION_DONE: enterWord = "done"; break;
                }
            if (info.actionLabel != null && info.actionLabel.length() > 0 && info.actionLabel.length() <= 6) enterWord = info.actionLabel.toString().toLowerCase();

            shift = 0; shiftByHand = false;
            build();
            capitals();
        }

        /** A capital at the start of a sentence, where the app typed into asks for that; never over a choice made by hand. */
        void capitals() {
            if (layout != ABC || shift == 2 || shiftByHand || editor == null) return;
            int want = 0;
            InputConnection ic = service.getCurrentInputConnection();
            if (ic != null && !password && (editor.inputType & InputType.TYPE_MASK_CLASS) == InputType.TYPE_CLASS_TEXT) {
                try { want = ic.getCursorCapsMode(editor.inputType) != 0 ? 1 : 0; } catch (Throwable ignored) { }
            }
            if (want != shift) { shift = want; invalidate(); }
        }

        // ---------- fingers ----------

        @Override public boolean onTouchEvent(MotionEvent e) {
            int action = e.getActionMasked(), index = e.getActionIndex();
            switch (action) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_POINTER_DOWN:
                    // a second finger comes down before the first has left: the first key is typed, as in quick typing
                    if (down != null) release(true);
                    finger = e.getPointerId(index);
                    press(at(e.getX(index), e.getY(index)), e.getX(index));
                    return true;
                case MotionEvent.ACTION_MOVE: {
                    int i = e.findPointerIndex(finger);
                    if (i >= 0 && down != null) move(e.getX(i), e.getY(i));
                    return true;
                }
                case MotionEvent.ACTION_UP:
                case MotionEvent.ACTION_POINTER_UP:
                    if (e.getPointerId(index) == finger) release(true);
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    release(false);
                    return true;
            }
            return super.onTouchEvent(e);
        }

        private void press(Key k, float x) {
            down = k; downX = x; held = false; sliding = false; repeats = 0;
            performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
            main.removeCallbacks(hold); main.removeCallbacks(repeat);
            if (k.kind == DELETE) { delete(); main.postDelayed(repeat, 380); }
            else if (k.more != null || k.kind == SPACE) main.postDelayed(hold, k.kind == SPACE ? 600 : 320);
            invalidate();
        }

        private void move(float x, float y) {
            if (held) {
                int cell = (int) Math.floor((x - stripX) / cellW);
                cell = Math.max(0, Math.min(down.more.length() - 1, cell));
                int now = stripBackwards ? down.more.length() - 1 - cell : cell;
                if (now != chosen) { chosen = now; invalidate(); }
                return;
            }
            if (down.kind == SPACE) {
                // along the space bar: the cursor follows, a letter for each short stretch
                float step = 14 * dp;
                if (!sliding && Math.abs(x - downX) > 1.6f * step) { sliding = true; slideX = x; main.removeCallbacks(hold); invalidate(); }
                while (sliding && Math.abs(x - slideX) >= step) {
                    boolean right = x > slideX;
                    service.sendDownUpKeyEvents(right ? KeyEvent.KEYCODE_DPAD_RIGHT : KeyEvent.KEYCODE_DPAD_LEFT);
                    slideX += right ? step : -step;
                }
                return;
            }
            if (down.kind == DELETE) return;
            // slid on to another key before lifting: that one is typed
            Key k = at(x, y);
            if (k != down) {
                main.removeCallbacks(hold);
                down = k; downX = x;
                if (k.kind == DELETE || k.kind == SPACE) { /* neither repeats nor slides unless it was pressed outright */ }
                else if (k.more != null) main.postDelayed(hold, 320);
                invalidate();
            }
        }

        private void release(boolean type) {
            main.removeCallbacks(hold); main.removeCallbacks(repeat);
            Key k = down;
            boolean wasHeld = held, wasSliding = sliding;
            int which = chosen;
            down = null; finger = -1; held = false; sliding = false;
            invalidate();
            if (k == null || !type) return;
            if (wasHeld) { if (which >= 0 && which < k.more.length()) write(cased(String.valueOf(k.more.charAt(which)))); return; }
            if (wasSliding) return;
            switch (k.kind) {
                case 0: write(cased(k.text)); break;
                case SPACE: space(); break;
                case ENTER: service.sendKeyChar('\n'); capitals(); break;
                case SHIFT: shiftPressed(); break;
                case SYMBOLS: show(SYM); break;
                case LETTERS: show(ABC); break;
                case MORE: show(SYM2); break;
                case LESS: show(SYM); break;
                case DELETE: break;   // done as it went down
            }
        }

        void letGo() { release(false); }

        private void holdDown() {
            if (down == null) return;
            if (down.kind == SPACE) {
                // held: Android's list of keyboards
                release(false);
                try { ((InputMethodManager) service.getSystemService(Context.INPUT_METHOD_SERVICE)).showInputMethodPicker(); } catch (Throwable ignored) { }
                return;
            }
            if (down.more == null) return;
            held = true; chosen = 0;
            performHapticFeedback(HapticFeedbackConstants.LONG_PRESS);
            int n = down.more.length();
            float width = n * cellW;
            // the first of them comes over the finger: the strip runs rightwards from a key on the left, leftwards from one on the right
            stripBackwards = down.x + down.w / 2 > getWidth() / 2f;
            float centre = down.x + down.w / 2;
            stripX = stripBackwards ? centre + cellW / 2 - width : centre - cellW / 2;
            stripX = Math.max(besideLeft + gap / 2f, Math.min(getWidth() - besideRight - gap / 2f - width, stripX));
            stripY = down.y - rowH - 6 * dp;
            invalidate();
        }

        private void again() {
            if (down == null || down.kind != DELETE) return;
            delete();
            repeats++;
            main.postDelayed(repeat, repeats > 14 ? 28 : 56);
        }

        private void show(String[] which) {
            layout = which;
            build();
            if (which == ABC) capitals();
        }

        private void shiftPressed() {
            long now = android.os.SystemClock.uptimeMillis();
            if (shift == 2) shift = 0;
            else if (now - shiftAt < 420) shift = 2;   // pressed twice: capitals stay
            else shift = shift == 1 ? 0 : 1;
            shiftByHand = true;
            shiftAt = now;
            invalidate();
        }

        private String cased(String s) {
            return layout == ABC && shift != 0 ? s.toUpperCase() : s;
        }

        // ---------- typing ----------

        private void write(String s) {
            InputConnection ic = service.getCurrentInputConnection();
            if (ic == null) return;
            ic.commitText(s, 1);
            if (shift == 1) { shift = 0; invalidate(); }
            shiftByHand = false;
            capitals();
        }

        private void space() {
            InputConnection ic = service.getCurrentInputConnection();
            if (ic == null) return;
            // two spaces after a word: a full stop and a space, where sentences are being written
            if (sentences) {
                CharSequence before = ic.getTextBeforeCursor(2, 0);
                if (before != null && before.length() == 2 && before.charAt(1) == ' ' && Character.isLetterOrDigit(before.charAt(0))) {
                    ic.beginBatchEdit();
                    ic.deleteSurroundingText(1, 0);
                    ic.commitText(". ", 1);
                    ic.endBatchEdit();
                    shiftByHand = false;
                    capitals();
                    return;
                }
            }
            write(" ");
        }

        private void delete() {
            InputConnection ic = service.getCurrentInputConnection();
            if (ic == null) return;
            CharSequence picked = ic.getSelectedText(0);
            if (picked != null && picked.length() > 0) ic.commitText("", 1);
            else service.sendDownUpKeyEvents(KeyEvent.KEYCODE_DEL);
            shiftByHand = false;
            capitals();
        }

        // ---------- drawing ----------

        @Override protected void onDraw(Canvas c) {
            fill.setColor(bg);
            c.drawRect(0, headroom, getWidth(), getHeight(), fill);
            float letter = Math.min(rowH * 0.46f, 26 * dp);
            for (ArrayList<Key> row : rows) {
                for (Key k : row) {
                    boolean pressed = k == down && !sliding;
                    boolean lit = pressed || k.kind == SHIFT && shift != 0 || k.kind == SPACE && sliding && k == down;
                    fill.setColor(lit ? accent : k.kind == 0 || k.kind == SPACE ? keyBg : keyBgSoft);
                    c.drawRect(k.x, k.y, k.x + k.w, k.y + k.h, fill);
                    int ink = lit ? 0xFFFFFFFF : fg;
                    float cx = k.x + k.w / 2, cy = k.y + k.h / 2;
                    switch (k.kind) {
                        case 0:
                            word(c, cased(k.text), cx, cy, letter, ink, light);
                            // the top row's number, small in the corner
                            if (k.more != null && layout == ABC && Character.isDigit(k.more.charAt(0)))
                                word(c, k.more.substring(0, 1), k.x + k.w - 8 * dp, k.y + 10 * dp, 10 * dp, lit ? 0xFFFFFFFF : dim, regular);
                            break;
                        case SPACE: if (!pad) word(c, "space", cx, cy, 13 * dp, lit ? 0xFFFFFFFF : dim, regular); break;
                        case SYMBOLS: word(c, "&123", cx, cy, 15 * dp, ink, regular); break;
                        case LETTERS: word(c, "abc", cx, cy, 16 * dp, ink, regular); break;
                        case MORE: word(c, "#+=", cx, cy, 15 * dp, ink, regular); break;
                        case LESS: word(c, "123", cx, cy, 15 * dp, ink, regular); break;
                        case ENTER:
                            if (!enterWord.isEmpty()) word(c, enterWord, cx, cy, enterWord.length() > 4 ? 13 * dp : 15 * dp, ink, regular);
                            else enterArrow(c, cx, cy, ink);
                            break;
                        case SHIFT: shiftArrow(c, cx, cy, ink); break;
                        case DELETE: deleteMark(c, cx, cy, ink); break;
                    }
                }
            }
            if (down == null) return;
            if (held) {
                int n = down.more.length();
                fill.setColor(mix(bg, fg, 0.24f));
                c.drawRect(stripX, stripY, stripX + n * cellW, stripY + rowH, fill);
                for (int i = 0; i < n; i++) {
                    int cell = stripBackwards ? n - 1 - i : i;
                    float x = stripX + cell * cellW;
                    if (i == chosen) { fill.setColor(accent); c.drawRect(x, stripY, x + cellW, stripY + rowH, fill); }
                    word(c, cased(String.valueOf(down.more.charAt(i))), x + cellW / 2, stripY + rowH / 2f, letter, i == chosen ? 0xFFFFFFFF : fg, light);
                }
            } else if (down.kind == 0 && !password) {
                // the letter under the finger, shown above it
                float w = Math.max(down.w, cellW) + 10 * dp, h = rowH + 4 * dp;
                float x = Math.max(0, Math.min(getWidth() - w, down.x + down.w / 2 - w / 2)), y = down.y - h - 4 * dp;
                fill.setColor(accent);
                c.drawRect(x, y, x + w, y + h, fill);
                word(c, cased(down.text), x + w / 2, y + h / 2, letter * 1.35f, 0xFFFFFFFF, light);
            }
        }

        private void word(Canvas c, String s, float cx, float cy, float size, int colour, Typeface face) {
            text.setTypeface(face);
            text.setTextSize(size);
            text.setColor(colour);
            c.drawText(s, cx, cy - (text.descent() + text.ascent()) / 2, text);
        }

        private void pen(int colour) {
            line.setColor(colour);
            line.setStrokeWidth(Math.max(2, 1.6f * dp));
        }

        /** An arrow pointing up: an outline, filled while capitals are held on, underlined while they stay on. */
        private void shiftArrow(Canvas c, float cx, float cy, int colour) {
            float u = 3.2f * dp;
            path.rewind();
            path.moveTo(cx, cy - 3 * u); path.lineTo(cx + 3 * u, cy); path.lineTo(cx + 1.4f * u, cy); path.lineTo(cx + 1.4f * u, cy + 2.4f * u);
            path.lineTo(cx - 1.4f * u, cy + 2.4f * u); path.lineTo(cx - 1.4f * u, cy); path.lineTo(cx - 3 * u, cy); path.close();
            pen(colour);
            if (shift != 0) { fill.setColor(colour); c.drawPath(path, fill); }
            c.drawPath(path, line);
            if (shift == 2) c.drawLine(cx - 1.6f * u, cy + 3.6f * u, cx + 1.6f * u, cy + 3.6f * u, line);
        }

        /** A tag pointing left with a cross in it. */
        private void deleteMark(Canvas c, float cx, float cy, int colour) {
            float u = 3.2f * dp;
            path.rewind();
            path.moveTo(cx - 3.6f * u, cy); path.lineTo(cx - 1.4f * u, cy - 2.2f * u); path.lineTo(cx + 3.4f * u, cy - 2.2f * u);
            path.lineTo(cx + 3.4f * u, cy + 2.2f * u); path.lineTo(cx - 1.4f * u, cy + 2.2f * u); path.close();
            pen(colour);
            c.drawPath(path, line);
            c.drawLine(cx + 0.1f * u, cy - 0.9f * u, cx + 1.9f * u, cy + 0.9f * u, line);
            c.drawLine(cx + 1.9f * u, cy - 0.9f * u, cx + 0.1f * u, cy + 0.9f * u, line);
        }

        /** Down and round to the left, for a new line. */
        private void enterArrow(Canvas c, float cx, float cy, int colour) {
            float u = 3.2f * dp;
            pen(colour);
            path.rewind();
            path.moveTo(cx + 3 * u, cy - 2 * u); path.lineTo(cx + 3 * u, cy + 1.2f * u); path.lineTo(cx - 3 * u, cy + 1.2f * u);
            path.moveTo(cx - 1.2f * u, cy - 0.6f * u); path.lineTo(cx - 3 * u, cy + 1.2f * u); path.lineTo(cx - 1.2f * u, cy + 3 * u);
            c.drawPath(path, line);
        }
    }
}
